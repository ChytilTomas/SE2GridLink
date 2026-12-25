using System.Diagnostics;
using Keen.VRage.Audio;
using Keen.VRage.Core.Game.GameSystems.Audio;
using Keen.VRage.Core.Game.Systems;
using SE2Core;

namespace SE2GridLink.Game;

/// <summary>Plays the game's own sounds, not placed in the world, as its menus do; so they follow the interface volume in the game's options, the computer voice the effects volume. Client thread.</summary>
internal static class Speaker
{
    private static readonly SoundGaps Gaps = new();
    private static readonly HashSet<Cue> Told = [];

    public static void Play(Session client, Cue cue, float volume)
    {
        if (volume <= 0 || client.IsUnloading || client.ExternalServices.TryGet<IAudioManager>() is not { IsLoaded: true } audio
            || !Gaps.Allows(cue, Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency))
            return;
        var sound = Sound.Of[cue];
        if (Told.Add(cue))      // an event the game no longer has stays silent; the log says so
            Log.Write($"SOUND {cue}: {sound.Event}{(audio.AudioEvents.IsDefaultOrEmpty || audio.AudioEvents.All(e => e.Path != sound.Event) ? " IS MISSING" : "")}");
        audio.PlayOneShot(new AudioEvent(sound.Event), sound.Volume * volume);
    }
}
