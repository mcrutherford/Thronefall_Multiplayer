using UnityEngine;

namespace ThronefallMP.Components;

// The game plays what its king does equally loud everywhere, as there is only one. Its listener is on the local pawn, so
// the other players' sounds only have to get a place, like those of the units, to become quieter with distance. Falling
// and coming back stay audible everywhere, as the others want to know.
public class PartnerSounds : MonoBehaviour
{
    // The edge of the screen is 25 to 35 away when zoomed out.
    private const float HoofbeatsFullWithin = 4f;
    private const float HoofbeatsSilentFrom = 50f;
    // The same as for the units, and for what ThronefallAudioManager plays at a place.
    private const float FightingFullWithin = 1f;
    private const float FightingSilentFrom = 80f;

    public AudioSource Everywhere { get; private set; }

    public static void AddTo(GameObject pawn)
    {
        var audio = pawn.GetComponentInChildren<PlayerCharacterAudio>(true);
        if (audio == null)
        {
            return;
        }

        foreach (var source in audio.GetComponentsInChildren<AudioSource>(true))
        {
            if (source == audio.stepAudioSource)
            {
                Fade(source, HoofbeatsFullWithin, HoofbeatsSilentFrom);
            }
            else
            {
                Fade(source, FightingFullWithin, FightingSilentFrom);
            }
        }

        var everywhere = audio.gameObject.AddComponent<AudioSource>();
        everywhere.playOnAwake = false;
        everywhere.spatialBlend = 0f;
        everywhere.volume = audio.dmgAudioSource.volume;
        everywhere.outputAudioMixerGroup = audio.dmgAudioSource.outputAudioMixerGroup;
        audio.gameObject.AddComponent<PartnerSounds>().Everywhere = everywhere;
    }

    private static void Fade(AudioSource source, float fullWithin, float silentFrom)
    {
        source.spatialBlend = 1f;
        source.rolloffMode = AudioRolloffMode.Linear;
        source.minDistance = fullWithin;
        source.maxDistance = silentFrom;
        // Corrections of a remote pawn's position would bend the pitch.
        source.dopplerLevel = 0f;
    }
}
