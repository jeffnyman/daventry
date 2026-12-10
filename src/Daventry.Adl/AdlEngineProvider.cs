using Daventry.Adl.Detection;
using Daventry.Adl.Educational;
using Daventry.Core.Hosting;
using Daventry.Core.Storage;

namespace Daventry.Adl;

/// <summary>
/// Recognises the Hi-Res Adventures and creates their engines. Port of ScummVM's ADL metaengine.
/// It also plays the first two of Sierra's Apple II educational games, Dragon's Keep and the Apple II
/// Troll's Tale, which ScummVM does not have: Applesoft BASIC games with Graphics Magician pictures,
/// ported here.
/// </summary>
public sealed class AdlEngineProvider : IEngineProvider
{
    /// <summary>The engine id of the ADL games, as <see cref="DetectedGame.EngineId"/> has it.</summary>
    public const string EngineId = "adl";

    /// <inheritdoc/>
    public string Id => EngineId;

    /// <summary>Where detection and the engines write their messages.</summary>
    public ILog Log { get; init; } = NullLog.Instance;

    /// <summary>Colour graphics; null takes each game's default (monochrome for Mystery House, colour for the rest).</summary>
    public bool? Color { get; init; }

    /// <summary>Darken every other line, as on a CRT.</summary>
    public bool Scanlines { get; init; }

    /// <summary>Draw the text window in white even in colour mode, ScummVM's default.</summary>
    public bool MonoText { get; init; } = true;

    /// <summary>The checkered cursor of later Apple II models.</summary>
    public bool Apple2eCursor { get; init; }

    /// <summary>Emulate the composite output to an NTSC TV, ScummVM's default; needs a true-colour host.</summary>
    public bool Ntsc { get; init; } = true;

    /// <inheritdoc/>
    public IReadOnlyList<DetectedGame> Detect(IGameContainer game)
        => [.. new AdlDetector(game, Log).Detect(), .. new EducationalDetector(game, Log).Detect()];

    /// <inheritdoc/>
    public Engine Create(IHost host, IGameContainer game, DetectedGame detected)
    {
        if (detected is EducationalDetectedGame educational)
        {
            if (educational.Unverified)
            {
                Log.Warning("adl.detect", $"{educational.Title}: the disk is not the dump this port was made from. The game may not play correctly.");
            }

            var educationalOptions = new DisplayOptions(Color ?? true, Scanlines, MonoText, Apple2eCursor, Ntsc);
            return educational.GameId switch
            {
                "dragonskeep" => new DragonsKeepEngine(host, game, educational, educationalOptions),
                "trollstale" => new TrollsTaleEngine(host, game, educational, educationalOptions),
                _ => throw new NotSupportedException($"{educational.Title}: no engine for {educational.GameId}."),
            };
        }

        if (detected is not AdlDetectedGame adl)
        {
            throw new ArgumentException("Not an ADL detection result.", nameof(detected));
        }

        if (adl.Unverified)
        {
            Log.Warning("adl.detect", $"{adl.Title}: the disk images are not in ScummVM's table. The game may not play correctly.");
        }

        var description = adl.Description;
        var options = new DisplayOptions(Color ?? description.ColorByDefault, Scanlines, MonoText, Apple2eCursor, Ntsc);

        return description.GameType switch
        {
            GameType.Hires0 => new HiResBaseEngine(host, game, adl, options),
            GameType.Hires1 when description.Version == GameVersion.Hr1Vf2 => new HiRes1EngineVf(host, game, adl, options),
            GameType.Hires1 => new HiRes1Engine(host, game, adl, options),
            GameType.Hires2 => new HiRes2Engine(host, game, adl, options),
            GameType.Hires3 => new HiRes3Engine(host, game, adl, options),
            GameType.Hires4 when description.Platform == AdlPlatform.Atari8Bit => new HiRes4EngineAtari(host, game, adl, options),
            GameType.Hires4 when description.Version == GameVersion.Hr4Lng => new HiRes4EngineLng(host, game, adl, options),
            GameType.Hires4 when description.Version == GameVersion.Hr4V11 => new HiRes4EngineV11(host, game, adl, options),
            GameType.Hires4 => new HiRes4EngineV10(host, game, adl, options),
            GameType.Hires5 => new HiRes5Engine(host, game, adl, options),
            GameType.Hires6 => new HiRes6Engine(host, game, adl, options),
            _ => throw new NotSupportedException($"{adl.Title}: unsupported game type {description.GameType}."),
        };
    }
}
