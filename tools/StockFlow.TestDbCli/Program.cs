using System.Text;
using System.Text.Json;

namespace StockFlow.TestDbCli;

internal static class Program
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    public static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;

        if (args.Length == 0)
        {
            WriteError("Debe indicar un subcomando (create-empty, create-populated, copy-existing, snapshot-create, snapshot-restore, inspect, delete-db, check-lock).");
            return 1;
        }

        var command = args[0].Trim().ToLowerInvariant();
        var options = ParseOptions(args.Skip(1).ToArray());

        try
        {
            switch (command)
            {
                case "create-empty":
                {
                    var dir = RequireOption(options, "--dir");
                    var root = RequireOption(options, "--authorized-root");
                    var result = TestDbOperations.CreateEmptyDatabase(dir, root);
                    WriteJson(result);
                    return 0;
                }
                case "create-populated":
                {
                    var dir = RequireOption(options, "--dir");
                    var root = RequireOption(options, "--authorized-root");
                    var result = TestDbOperations.CreatePopulatedDatabase(dir, root);
                    WriteJson(result);
                    return 0;
                }
                case "copy-existing":
                {
                    var source = RequireOption(options, "--source");
                    var destDir = RequireOption(options, "--dest-dir");
                    var root = RequireOption(options, "--authorized-root");
                    var result = TestDbOperations.CopyExistingDatabase(source, destDir, root);
                    WriteJson(result);
                    return 0;
                }
                case "snapshot-create":
                {
                    var dbDir = RequireOption(options, "--db-dir");
                    var snapshotFile = RequireOption(options, "--snapshot-file");
                    var dbRoot = RequireOption(options, "--authorized-root");
                    var snapRoot = RequireOption(options, "--snapshots-root");
                    var path = TestDbOperations.CreateSnapshot(dbDir, snapshotFile, dbRoot, snapRoot);
                    WriteJson(new { SnapshotPath = path });
                    return 0;
                }
                case "snapshot-restore":
                {
                    var dbDir = RequireOption(options, "--db-dir");
                    var snapshotFile = RequireOption(options, "--snapshot-file");
                    var dbRoot = RequireOption(options, "--authorized-root");
                    var snapRoot = RequireOption(options, "--snapshots-root");
                    var result = TestDbOperations.RestoreSnapshot(dbDir, snapshotFile, dbRoot, snapRoot);
                    WriteJson(result);
                    return 0;
                }
                case "inspect":
                {
                    var dbDir = RequireOption(options, "--db-dir");
                    var result = TestDbOperations.InspectDatabase(dbDir);
                    WriteJson(result);
                    return 0;
                }
                case "delete-db":
                {
                    var dbDir = RequireOption(options, "--db-dir");
                    var dbRoot = RequireOption(options, "--authorized-root");
                    TestDbOperations.DeleteDatabase(dbDir, dbRoot);
                    WriteJson(new { Deleted = true, DirectoryPath = Path.GetFullPath(dbDir) });
                    return 0;
                }
                case "check-lock":
                {
                    var dbDir = RequireOption(options, "--db-dir");
                    var inUse = DataDirectoryLock.IsInUse(dbDir);
                    WriteJson(new { IsInUse = inUse });
                    return 0;
                }
                default:
                    WriteError($"Subcomando desconocido: '{command}'.");
                    return 1;
            }
        }
        catch (Exception ex)
        {
            WriteError(ex.Message);
            return 2;
        }
    }

    private static Dictionary<string, string> ParseOptions(string[] rawArgs)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < rawArgs.Length; i++)
        {
            var key = rawArgs[i];
            if (!key.StartsWith("--", StringComparison.Ordinal))
                throw new ArgumentException($"Argumento inesperado: '{key}'.");

            if (i + 1 >= rawArgs.Length)
                throw new ArgumentException($"Falta el valor para el parámetro '{key}'.");

            if (result.ContainsKey(key))
                throw new ArgumentException($"El parámetro '{key}' está duplicado.");

            result[key] = rawArgs[++i];
        }

        return result;
    }

    private static string RequireOption(Dictionary<string, string> options, string key)
    {
        if (!options.TryGetValue(key, out var value) || string.IsNullOrWhiteSpace(value))
            throw new ArgumentException($"El parámetro obligatorio '{key}' no fue proporcionado.");

        return value;
    }

    private static void WriteJson<T>(T payload)
    {
        Console.WriteLine(JsonSerializer.Serialize(payload, JsonOptions));
    }

    private static void WriteError(string message)
    {
        Console.Error.WriteLine(message);
    }
}
