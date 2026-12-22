using System.Formats.Tar;
using System.IO.Compression;
using System.Security.Cryptography;
using Base.Web.Backup;
using DockerApp.Adopt;
using DockerApp.Backup;
using DockerApp.Copies;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

namespace DockerApp.Tests;

/// <summary>Decision 210, the parts that need no machine: the archive of an import root, the key file beside the sets, and the folders that can be made again.</summary>
public class BackupPlanTests
{
    private static ImportFiles Files(string root) =>
        new(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["DOCKER_IMPORT_ROOTS"] = "/opt/kept=" + root }).Build(), NullLogger<ImportFiles>.Instance);

    private static Dictionary<string, string> Read(byte[] tarGz)
    {
        var found = new Dictionary<string, string>(StringComparer.Ordinal);
        using var tar = new TarReader(new GZipStream(new MemoryStream(tarGz), CompressionMode.Decompress));
        while (tar.GetNextEntry() is { } e)
        {
            if (e.EntryType != TarEntryType.RegularFile) continue;
            using var text = new StreamReader(e.DataStream ?? Stream.Null);
            found[e.Name] = text.ReadToEnd();
        }
        return found;
    }

    [Fact]
    public void The_archive_of_an_import_root_holds_its_regular_files_and_follows_no_link()
    {
        var root = Directory.CreateTempSubdirectory("kept").FullName;
        var outside = Directory.CreateTempSubdirectory("outside").FullName;
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "shop", "data"));
            File.WriteAllText(Path.Combine(root, "shop", "compose.yml"), "services: {}");
            File.WriteAllText(Path.Combine(root, "shop", ".env"), "A=1");
            File.WriteAllText(Path.Combine(root, "shop", "data", "empty"), "");
            File.WriteAllText(Path.Combine(outside, "secret"), "not ours");
            File.CreateSymbolicLink(Path.Combine(root, "shop", "link"), Path.Combine(outside, "secret"));
            Directory.CreateSymbolicLink(Path.Combine(root, "way-out"), outside);
            var made = Files(root).Archive(new ImportRoot("/opt/kept", root), default)!;
            var files = Read(made.TarGz);
            Assert.Equal(["shop/.env", "shop/compose.yml", "shop/data/empty"], files.Keys.Order(StringComparer.Ordinal));
            Assert.Equal("A=1", files["shop/.env"]);
            Assert.DoesNotContain("not ours", files.Values);
            Assert.Equal(new SkippedItem("/opt/kept", ImportFiles.Links), Assert.Single(made.Left));
            Assert.Null(Files(root).Archive(new ImportRoot("/opt/gone", root + "-gone"), default));
        }
        finally { Directory.Delete(root, true); Directory.Delete(outside, true); }
    }

    [Fact]
    public void A_root_too_large_keeps_the_compose_and_environment_files_and_says_so()
    {
        var root = Directory.CreateTempSubdirectory("kept").FullName;
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "a"));
            File.WriteAllBytes(Path.Combine(root, "a", "model.bin"), new byte[ImportFiles.MostFile + 1]);
            for (var i = 0; i < ImportFiles.MostFiles; i++) File.WriteAllText(Path.Combine(root, "a", "f" + i.ToString("D5")), "x");
            Directory.CreateDirectory(Path.Combine(root, "z", "deep"));
            File.WriteAllText(Path.Combine(root, "z", "deep", "docker-compose.yaml"), "services: {}");
            var made = Files(root).Archive(new ImportRoot("/opt/kept", root), default)!;
            var files = Read(made.TarGz);
            Assert.Equal(ImportFiles.MostFiles, made.Files);
            Assert.Contains("z/deep/docker-compose.yaml", files.Keys);                  // taken first, however deep
            Assert.DoesNotContain("a/model.bin", files.Keys);
            Assert.Contains(made.Left, l => l.Reason == ImportFiles.Limit);
            Assert.True(ImportFiles.Covers([new ImportRoot("/opt/kept", root)], "/opt/kept/a"));
            Assert.False(ImportFiles.Covers([new ImportRoot("/opt/kept", root)], "/opt/keptx"));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public async Task The_key_file_beside_the_sets_is_written_opens_a_set_and_is_removed_when_the_person_switches_back()
    {
        var folder = Directory.CreateTempSubdirectory("target").FullName;
        try
        {
            var key = RandomNumberGenerator.GetBytes(32);
            var target = new FolderMachineTarget("t", folder);
            Assert.False(await KeyBeside.ApplyAsync(target, false, key, default));
            Assert.False(Directory.Exists(Path.Combine(folder, "key")));
            Assert.True(await KeyBeside.ApplyAsync(target, true, key, default));
            var file = Path.Combine(folder, "key", KeyBeside.FileName(key));
            Assert.True(File.Exists(file));
            if (!OperatingSystem.IsWindows()) Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(file));
            Assert.Empty(await target.ListSetsAsync(default));                                  // the key folder is no set
            using var sealedText = new MemoryStream();
            await EncryptedStream.EncryptAsync(new MemoryStream("manifest"u8.ToArray()), sealedText, key, default);
            var (plain, used) = await KeyBeside.OpenManifestAsync(target, sealedText.ToArray(), RandomNumberGenerator.GetBytes(32), default);       // another install's set
            Assert.Equal("manifest"u8.ToArray(), plain);
            Assert.Equal(key, used);
            Assert.False(await KeyBeside.ApplyAsync(target, false, key, default));
            Assert.False(Directory.Exists(Path.Combine(folder, "key")));
            await Assert.ThrowsAsync<BackupException>(() => KeyBeside.OpenManifestAsync(target, sealedText.ToArray(), RandomNumberGenerator.GetBytes(32), default));
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void A_folder_that_can_be_made_again_is_a_plain_one_and_never_a_databases()
    {
        static VolumeMount M(string target, string? subpath, bool engine = false) => new("v", engine ? "db" : "app", target, subpath, engine, engine);
        var shared = new[] { M("/data", "app"), M("/var/lib/postgresql", "postgres", true) };
        Assert.Equal(["app/cache"], VolumeRules.Skippable(["app/cache", "/app/cache/thumbs", "postgres", "postgres/18", "", "..", "a*"], shared));
        Assert.Empty(VolumeRules.Skippable(["app"], [M("/var/lib/postgresql/data", null, true), M("/x", null)]));       // the database keeps the whole volume
        Assert.Empty(VolumeRules.Skippable(["pg"], [M("/var/lib/postgresql", "pg/18", true)]));                          // it holds a database's folder
        Assert.Equal("app/cache", VolumeRules.InVolume("/data/cache", "/data", "app"));
        Assert.Equal("cache", VolumeRules.InVolume("/data/cache/", "/data/", null));
        Assert.Null(VolumeRules.InVolume("/data", "/data", null));                                                          // never the whole volume
        Assert.Null(VolumeRules.InVolume("/other/cache", "/data", null));
    }
}
