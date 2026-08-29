using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

return await ReleaseTool.RunAsync(args);

public static class ReleaseTool
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
    };

    public static async Task<int> RunAsync(string[] args)
    {
        try
        {
            if (args.Length == 0)
            {
                PrintUsage();
                return 0;
            }

            var command = args[0].ToLowerInvariant();
            var options = ParseOptions(args.Skip(1).ToArray());
            switch (command)
            {
                case "public-key":
                    ExportPublicKey(Required(options, "private-key"), Required(options, "output"));
                    return 0;
                case "manifest":
                    await WriteManifestAsync(options);
                    return 0;
                default:
                    throw new ArgumentException($"Unknown command '{command}'.");
            }
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception.Message);
            return 1;
        }
    }

    private static async Task WriteManifestAsync(IReadOnlyDictionary<string, string> options)
    {
        var installerPath = Path.GetFullPath(Required(options, "installer"));
        var outputPath = Path.GetFullPath(Required(options, "output"));
        var version = Required(options, "version");
        var privateKeyPath = Path.GetFullPath(Required(options, "private-key"));
        if (!File.Exists(installerPath)) throw new FileNotFoundException("Installer was not found.", installerPath);
        if (!File.Exists(privateKeyPath)) throw new FileNotFoundException("Manifest private key was not found.", privateKeyPath);
        if (!Version.TryParse(version.Split('-', 2)[0], out _)) throw new ArgumentException("Version is invalid.");

        var minimumVersion = Optional(options, "minimum-version");
        var mandatory = bool.TryParse(Optional(options, "mandatory"), out var required) && required;
        var notesFile = Optional(options, "notes-file");
        var releaseNotes = !string.IsNullOrWhiteSpace(notesFile) && File.Exists(notesFile)
            ? await File.ReadAllTextAsync(notesFile)
            : $"TOOL VIETSUB Studio {version}";
        var publishedAtUtc = DateTimeOffset.UtcNow;
        var installer = new FileInfo(installerPath);
        await using var installerStream = installer.OpenRead();
        var sha256 = Convert.ToHexString(await SHA256.HashDataAsync(installerStream)).ToLowerInvariant();
        var signerThumbprint = NormalizeThumbprint(Optional(options, "signer-thumbprint"));
        var unsignedManifest = new ReleaseManifest(
            1,
            "TOOL_VIETSUB",
            Optional(options, "channel") ?? "stable",
            Optional(options, "platform") ?? "win-x64",
            version,
            minimumVersion,
            mandatory,
            publishedAtUtc,
            installer.Name,
            installer.Length,
            sha256,
            signerThumbprint,
            releaseNotes.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n'),
            string.Empty);

        using var rsa = RSA.Create();
        rsa.ImportFromPem(await File.ReadAllTextAsync(privateKeyPath));
        var signature = rsa.SignData(
            Encoding.UTF8.GetBytes(CreateSigningPayload(unsignedManifest)),
            HashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1);
        var manifest = unsignedManifest with { ManifestSignature = Convert.ToBase64String(signature) };
        Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);
        var tempPath = outputPath + ".tmp";
        await File.WriteAllTextAsync(tempPath, JsonSerializer.Serialize(manifest, JsonOptions));
        File.Move(tempPath, outputPath, overwrite: true);
        Console.WriteLine(outputPath);
    }

    private static void ExportPublicKey(string privateKeyPath, string outputPath)
    {
        using var rsa = RSA.Create();
        rsa.ImportFromPem(File.ReadAllText(privateKeyPath));
        var resolvedOutput = Path.GetFullPath(outputPath);
        Directory.CreateDirectory(Path.GetDirectoryName(resolvedOutput)!);
        File.WriteAllText(resolvedOutput, rsa.ExportSubjectPublicKeyInfoPem());
        Console.WriteLine(resolvedOutput);
    }

    private static string CreateSigningPayload(ReleaseManifest manifest) => string.Join('\n',
        manifest.SchemaVersion.ToString(CultureInfo.InvariantCulture),
        manifest.AppId,
        manifest.Channel.ToLowerInvariant(),
        manifest.Platform.ToLowerInvariant(),
        manifest.Version,
        manifest.MinimumVersion ?? string.Empty,
        manifest.Mandatory ? "true" : "false",
        manifest.PublishedAtUtc.UtcDateTime.ToString("O", CultureInfo.InvariantCulture),
        manifest.InstallerFileName,
        manifest.InstallerSizeBytes.ToString(CultureInfo.InvariantCulture),
        manifest.InstallerSha256.ToLowerInvariant(),
        NormalizeThumbprint(manifest.SignerThumbprint) ?? string.Empty,
        manifest.ReleaseNotes.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n'));

    private static Dictionary<string, string> ParseOptions(string[] args)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (var index = 0; index < args.Length; index += 2)
        {
            if (!args[index].StartsWith("--", StringComparison.Ordinal) || index + 1 >= args.Length)
            {
                throw new ArgumentException("Options must use --name value pairs.");
            }

            result[args[index][2..]] = args[index + 1];
        }

        return result;
    }

    private static string Required(IReadOnlyDictionary<string, string> options, string name) =>
        options.TryGetValue(name, out var value) && !string.IsNullOrWhiteSpace(value)
            ? value
            : throw new ArgumentException($"Missing --{name}.");

    private static string? Optional(IReadOnlyDictionary<string, string> options, string name) =>
        options.TryGetValue(name, out var value) && !string.IsNullOrWhiteSpace(value) ? value : null;

    private static string? NormalizeThumbprint(string? value) =>
        string.IsNullOrWhiteSpace(value)
            ? null
            : value.Replace(" ", string.Empty, StringComparison.Ordinal).ToUpperInvariant();

    private static void PrintUsage()
    {
        Console.WriteLine("TOOL_VIETSUB_SETUP release helper");
        Console.WriteLine("  public-key --private-key <pem> --output <pem>");
        Console.WriteLine("  manifest --installer <exe> --output <json> --private-key <pem> --version <semver> [...]");
        Console.WriteLine("Use Publish-Release.ps1 for the complete release workflow.");
    }

    private sealed record ReleaseManifest(
        int SchemaVersion,
        string AppId,
        string Channel,
        string Platform,
        string Version,
        string? MinimumVersion,
        bool Mandatory,
        DateTimeOffset PublishedAtUtc,
        string InstallerFileName,
        long InstallerSizeBytes,
        string InstallerSha256,
        string? SignerThumbprint,
        string ReleaseNotes,
        string ManifestSignature);
}
