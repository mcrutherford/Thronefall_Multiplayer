using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using JetBrains.Annotations;
using Steamworks;
using ThronefallMP.UI;
using UnityEngine;

namespace ThronefallMP.Network;

// Transfers the host's mod DLL to a joining Steam friend whose version differs. Deliberately independent of the
// packet protocol (own channels, fixed byte layout) so that it keeps working between any two mod versions.
public class ModUpdater : MonoBehaviour
{
    private readonly SteamChannel _requests = new(RawChannel.UpdateRequest, "Updater");
    private readonly SteamChannel _responses = new(RawChannel.Update, "Updater");
    private const string Magic = "TFMPDLL1";
    public const int MaxDllSize = 500 * 1024;
    private const float TimeoutSeconds = 30f;

    private static string DllPath => typeof(Plugin).Assembly.Location;

    // An update was installed and the game not started again since.
    private static bool _installed;
    private static string RunningDll => _installed ? DllPath + ".old" : DllPath;

    [UsedImplicitly] private Callback<SteamNetworkingMessagesSessionRequest_t> _sessionRequest;
    private CSteamID _awaitingFrom = CSteamID.Nil;
    private CSteamID _awaitingLobby = CSteamID.Nil;
    private float _awaitingSince;

    private void Awake()
    {
        try
        {
            if (File.Exists(DllPath + ".old"))
            {
                File.Delete(DllPath + ".old");
            }
        }
        catch (Exception e)
        {
            Plugin.Log.LogWarning($"Updater> could not remove old dll: {e.Message}");
        }
    }

    private void Start()
    {
        if (SteamManager.Initialized)
        {
            _sessionRequest = Callback<SteamNetworkingMessagesSessionRequest_t>.Create(OnSessionRequest);
        }
    }

    // Called from Network.OnLobbyEntered before connecting. Returns true when the join is taken over here.
    public bool HandleVersionMismatch(CSteamID lobby)
    {
        var hostVersion = SteamMatchmaking.GetLobbyData(lobby, "version");
        if (string.IsNullOrEmpty(hostVersion) || hostVersion == Plugin.VersionString)
        {
            return false;
        }

        var owner = SteamMatchmaking.GetLobbyOwner(lobby);
        var hostName = SteamFriends.GetFriendPersonaName(owner);
        var shownVersion = hostVersion.Replace("thronefall_mp_", "");
        Plugin.Log.LogInfo($"Updater> version mismatch, host {hostVersion}, local {Plugin.VersionString}");

        if (SteamFriends.GetFriendRelationship(owner) != EFriendRelationship.k_EFriendRelationshipFriend)
        {
            Leave(lobby);
            UIManager.CreateMessageDialog("Different mod version",
                $"{hostName} runs Multiplayer v{shownVersion}, you run v{PluginInfo.PLUGIN_VERSION}.\n" +
                "Automatic update only works from Steam friends.");
            return true;
        }

        UIManager.LobbyListPanel.ShowHideConnectingDialog(false);
        var dialog = UIManager.CreateMessageDialog("Update available",
            $"{hostName} runs Multiplayer v{shownVersion}, you run v{PluginInfo.PLUGIN_VERSION}.\n" +
            "Download the host's version?",
            "Update",
            onClick: () => RequestDll(lobby, owner));
        dialog.SecondButtonText = "Cancel";
        dialog.OnSecondClick += () => Leave(lobby);
        return true;
    }

    private void RequestDll(CSteamID lobby, CSteamID owner)
    {
        _awaitingFrom = owner;
        _awaitingLobby = lobby;
        _awaitingSince = Time.realtimeSinceStartup;
        UIManager.LobbyListPanel.ShowHideConnectingDialog(true);
        _requests.Send(owner, Encoding.ASCII.GetBytes(Magic));
        Plugin.Log.LogInfo($"Updater> requested dll from {owner.m_SteamID}");
    }

    private void Update()
    {
        if (!SteamManager.Initialized)
        {
            return;
        }

        var network = Plugin.Instance.Network;
        if (network.Online && network.Server)
        {
            _requests.Receive(HandleRequest);
        }

        if (_awaitingFrom != CSteamID.Nil)
        {
            _responses.Receive(HandleResponse);
            if (_awaitingFrom != CSteamID.Nil && Time.realtimeSinceStartup - _awaitingSince > TimeoutSeconds)
            {
                Fail("The host did not answer. Is the host running a mod version with the updater?");
            }
        }
    }

    private void OnSessionRequest(SteamNetworkingMessagesSessionRequest_t request)
    {
        var id = request.m_identityRemote.GetSteamID();
        var network = Plugin.Instance.Network;
        if (network.Server && Network.LobbyMembers(network.Lobby).Contains(id))
        {
            SteamNetworkingMessages.AcceptSessionWithUser(ref request.m_identityRemote);
        }
    }

    private void HandleRequest(CSteamID sender, byte[] data)
    {
        var network = Plugin.Instance.Network;
        if (!Network.LobbyMembers(network.Lobby).Contains(sender) || Encoding.ASCII.GetString(data) != Magic)
        {
            return;
        }

        var dll = File.ReadAllBytes(RunningDll);
        if (dll.Length > MaxDllSize)
        {
            Plugin.Log.LogError($"Updater> dll too large to send ({dll.Length} bytes)");
            return;
        }

        byte[] hash;
        using (var sha = SHA256.Create())
        {
            hash = sha.ComputeHash(dll);
        }

        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write(Magic);
        writer.Write(Plugin.VersionString);
        writer.Write(hash);
        writer.Write(dll.Length);
        writer.Write(dll);
        writer.Flush();
        _responses.Send(sender, stream.ToArray());
        Plugin.Log.LogInfo($"Updater> sent dll ({dll.Length} bytes) to {sender.m_SteamID}");
    }

    private void HandleResponse(CSteamID sender, byte[] data)
    {
        if (sender != _awaitingFrom)
        {
            return;
        }

        try
        {
            using var reader = new BinaryReader(new MemoryStream(data));
            if (reader.ReadString() != Magic)
            {
                throw new InvalidDataException("bad header");
            }

            var version = reader.ReadString();
            var hash = reader.ReadBytes(32);
            var length = reader.ReadInt32();
            if (length <= 0 || length > MaxDllSize)
            {
                throw new InvalidDataException($"bad length {length}");
            }

            var dll = reader.ReadBytes(length);
            using (var sha = SHA256.Create())
            {
                if (dll.Length != length || !sha.ComputeHash(dll).SequenceEqual(hash) || dll[0] != 'M' || dll[1] != 'Z')
                {
                    throw new InvalidDataException("checksum mismatch");
                }
            }

            Leave(_awaitingLobby);
            _awaitingFrom = CSteamID.Nil;
            InstallDll(dll, version.Replace("thronefall_mp_", ""));
        }
        catch (Exception e)
        {
            Fail($"The update failed: {e.Message}");
        }
    }

    // The DLL that is running cannot be overwritten or deleted on Windows, only renamed. The next start removes it.
    internal static void Replace(string path, byte[] dll, ref bool installed)
    {
        var temp = path + ".new";
        File.WriteAllBytes(temp, dll);
        if (!installed)
        {
            File.Delete(path + ".old");
            File.Move(path, path + ".old");
            installed = true;
        }

        // Replaces the one of an earlier update that has not been started yet.
        File.Copy(temp, path, true);
        File.Delete(temp);
    }

    public static void InstallDll(byte[] dll, string version)
    {
        Replace(DllPath, dll, ref _installed);
        Plugin.Log.LogInfo($"Updater> installed {version}");
        var dialog = UIManager.CreateMessageDialog("Updated",
            $"Installed Multiplayer v{version}.\n" +
            (UnderWine ? "Start the game again to use it." : "The game restarts to use it."),
            UnderWine ? "Quit game" : "Restart game",
            onClick: Restart);
        // The download can end while a level is running. The next start uses the new version in any case.
        dialog.SecondButtonText = "Later";
        dialog.BackPressesButton = false;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string module);

    [DllImport("kernel32.dll", CharSet = CharSet.Ansi)]
    private static extern IntPtr GetProcAddress(IntPtr module, string function);

    // Linux and the Steam Deck (Proton), which have no PowerShell to start the game again with.
    private static bool UnderWine
    {
        get
        {
            try
            {
                return GetProcAddress(GetModuleHandle("ntdll.dll"), "wine_get_version") != IntPtr.Zero;
            }
            catch (Exception)
            {
                return false;
            }
        }
    }

    // Steam ignores a launch while the game is still running, so a hidden helper waits for this process to exit.
    private static void Restart()
    {
        if (UnderWine)
        {
            Application.Quit();
            return;
        }

        try
        {
            var pid = System.Diagnostics.Process.GetCurrentProcess().Id;
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = "-NoProfile -WindowStyle Hidden -Command " +
                            $"\"Wait-Process -Id {pid} -ErrorAction SilentlyContinue; Start-Process 'steam://rungameid/2239150'\"",
                CreateNoWindow = true,
                UseShellExecute = false
            });
        }
        catch (Exception e)
        {
            Plugin.Log.LogWarning($"Updater> could not schedule restart: {e.Message}");
        }

        Application.Quit();
    }

    public void CancelDownload()
    {
        if (_awaitingFrom != CSteamID.Nil)
        {
            _awaitingFrom = CSteamID.Nil;
            SteamMatchmaking.LeaveLobby(_awaitingLobby);
        }
    }

    private void Fail(string message)
    {
        Plugin.Log.LogError($"Updater> {message}");
        Leave(_awaitingLobby);
        _awaitingFrom = CSteamID.Nil;
        UIManager.CreateMessageDialog("Update failed", message);
    }

    private static void Leave(CSteamID lobby)
    {
        if (lobby != CSteamID.Nil)
        {
            SteamMatchmaking.LeaveLobby(lobby);
        }
        UIManager.LobbyListPanel.CloseConnectingDialog();
        // Joining from inside a game has already left that one.
        var network = Plugin.Instance.Network;
        if (network.Online && !network.Lobby.IsValid())
        {
            network.Local();
        }
    }
}
