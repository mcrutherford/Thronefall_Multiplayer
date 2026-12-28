namespace ThronefallMP;

// Where this machine is, or on its way to.
public static class Scenes
{
    public const string StartMenu = "_StartMenu";

    // Null until the first change after the start.
    public static string Current { get; internal set; }

    // The map, also Craaghelm's.
    public static bool InLevelSelect { get; internal set; }

    public static bool IsLevelSelect(string scene)
    {
        var manager = SceneTransitionManager.instance;
        return manager != null && (scene == manager.levelSelectScene || scene == manager.levelSelectSceneCraaghelm);
    }
}
