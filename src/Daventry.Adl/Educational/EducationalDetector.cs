using System.Security.Cryptography;
using Daventry.Core.Formats;
using Daventry.Core.Hosting;
using Daventry.Core.Storage;

namespace Daventry.Adl.Educational;

/// <summary>A game of Sierra's 1983 Apple II educational line, found on a DOS 3.3 disk.</summary>
/// <param name="GameId">The game, as the detection table names it.</param>
/// <param name="Title">The game's title.</param>
/// <param name="Extra">Notes on the release: "unverified dump" for an unknown disk.</param>
/// <param name="DiskFile">The disk image in the container.</param>
/// <param name="Unverified">The disk is not the dump the port was made from.</param>
internal sealed record EducationalDetectedGame(string GameId, string Title, string? Extra, string DiskFile, bool Unverified)
    : DetectedGame(AdlEngineProvider.EngineId, GameId, Title, Extra, "en", "apple2");

/// <summary>
/// Finds the Apple II educational games Sierra wrote in Applesoft BASIC, with pictures made with the
/// Graphics Magician: Dragon's Keep and the Apple II Troll's Tale (1983). ScummVM does not have them. A DOS 3.3 disk is
/// recognised by its catalog; it is a known release when its programs match the dump the port was
/// made from (the woz-a-day collection's).
/// </summary>
internal sealed class EducationalDetector(IGameContainer game, ILog? log = null)
{
    private static readonly string[] CandidateExtensions = [".woz", ".nib", ".dsk", ".do", ".po", ".img"];

    private static readonly Description[] Descriptions =
    [
        new("dragonskeep", "Dragon's Keep", ["DRAGON HELLO", "GAME", "TEACH", "PICDRAWF", "CODE", "HERE", "GONE", "MESSAGE"], "GAME", "e4612c27c59aa16229a820ccd425fe2b"),
        new("trollstale", "Troll's Tale", ["TROLL HELLO", "GAME", "TEACH", "PICDRAWF", "CODE", "HERE", "GONE", "MESSAGE"], "GAME", "9156e20e578ea9ba28f01d226b4ec7cc"),
    ];

    private readonly ILog _log = log ?? NullLog.Instance;

    public IReadOnlyList<EducationalDetectedGame> Detect()
    {
        var found = new List<EducationalDetectedGame>();
        foreach (var name in game.EnumerateFiles())
        {
            if (!CandidateExtensions.Contains(Path.GetExtension(name), StringComparer.OrdinalIgnoreCase))
            {
                continue;
            }

            long length = game.GetLength(name);
            if (length is < 100 * 1024 or > 1024 * 1024)
            {
                continue;
            }

            try
            {
                if (DiskImage.Open(game, name, _log) is not { } disk)
                {
                    continue;
                }

                var files = AppleDosFiles.Open(disk);
                foreach (var description in Descriptions)
                {
                    if (description.Files.All(files.Exists))
                    {
                        bool known = Md5(files, description.KeyFile) == description.KeyMd5;
                        found.Add(new EducationalDetectedGame(description.GameId, description.Title, known ? null : "unverified dump", name, !known));
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or IndexOutOfRangeException or ArgumentException)
            {
                _log.Debug("adl.detect", $"Skipping '{name}': {ex.Message}");
            }
        }

        return found;
    }

    /// <summary>The MD5 of a file on the disk as DOS reads it, for tests and the table above.</summary>
    internal static string Md5(AppleDosFiles files, string fileName)
    {
        var stream = files.CreateReadStream(fileName);
        var bytes = new byte[stream.Size];
        stream.Read(bytes);
        return Convert.ToHexStringLower(MD5.HashData(bytes));
    }

    private sealed record Description(string GameId, string Title, string[] Files, string KeyFile, string KeyMd5);
}
