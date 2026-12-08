using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;

internal static class ArchiveSourceScenarios
{
    internal static async Task RunAsync(string output, string fixtures,
        Func<string, int, bool, string[], Task<CommandResult>> run,
        Func<string, int, bool, string?, string[], Task<CommandResult>> runInput,
        Action<string, bool, string> check, Action<string, string> skip, string python)
    {
        // 起こり得る失敗と期待結果は実装前にnested-archive-source/e2e-failure-plan.mdへ固定。
        var root = Path.GetFullPath("tests/Fixtures/Archives/Sources");
        var work = Path.Combine(fixtures, "archive-sources"); Directory.CreateDirectory(work);
        var originals = Directory.GetFiles(root).ToDictionary(path => path, Hash);
        check("source fixed manifest SHA", Hash(Path.Combine(root, "manifest.json")) == "07AB91DD960B1369E61182261C958AF611B03E0E44CD3387A9E50ADB324DF2FE", "");
        using var golden = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(root, "manifest.json")));
        var products = new List<object>();
        var cases = golden.RootElement.GetProperty("cases").EnumerateArray().ToArray();
        foreach (var item in golden.RootElement.GetProperty("files").EnumerateArray())
        {
            var path = Path.Combine(root, item.GetProperty("name").GetString()!);
            check("source fixed original " + Path.GetFileName(path), Hash(path) == item.GetProperty("sha256").GetString()
                && new FileInfo(path).Length == item.GetProperty("bytes").GetInt64(), "");
        }
        foreach (var item in cases)
        {
            var name = item.GetProperty("name").GetString()!;
            var path = Path.Combine(root, item.GetProperty("file").GetString()!);
            var chain = item.GetProperty("chain").EnumerateArray().Select(entry => entry.GetString()!).ToArray();
            var descriptor = Descriptor(name, path, chain);
            var passwords = item.TryGetProperty("passwords", out var passwordJson)
                ? string.Join('\n', passwordJson.EnumerateArray().Select(entry => entry.GetString())) + "\n" : null;
            var result = await Execute("source-list-" + name, 0, true, passwords, ["--archive-source-list", descriptor]);
            if (result.ExitCode != 0) continue;
            using var list = JsonDocument.Parse(result.Stdout);
            VerifyManifest(name, list.RootElement, item.GetProperty("entries"));
            var source = list.RootElement.GetProperty("source");
            check("source root and chain " + name, source.GetProperty("rootPath").GetString() == path
                && source.GetProperty("rootSha256").GetString() == Hash(path)
                && source.GetProperty("entryChain").EnumerateArray().Select(entry => entry.GetString()).SequenceEqual(chain), "physical root and virtual chain retained separately");
            if (item.TryGetProperty("decodedBytes", out var decodedJson))
            {
                var decoded = decodedJson.GetInt64();
                var exact = Descriptor(name + "-decoded-exact", path, chain, new() { ["maximumDecodedBytes"] = decoded });
                var boundary = await Execute("source-decoded-exact-" + name, 0, true, passwords, ["--archive-source-list", exact]);
                if (boundary.ExitCode == 0)
                {
                    using var boundaryJson = JsonDocument.Parse(boundary.Stdout);
                    VerifyManifest(name + "-decoded-exact", boundaryJson.RootElement, item.GetProperty("entries"));
                }
                var below = Descriptor(name + "-decoded-below", path, chain, new() { ["maximumDecodedBytes"] = decoded - 1 });
                await Reject(name + "-decoded-below", below, "leaf.txt", passwords);
            }
            if (item.TryGetProperty("maximumEntries", out var countJson))
            {
                var count = countJson.GetInt64();
                var exact = Descriptor(name + "-items-exact", path, chain, new() { ["maximumEntries"] = count });
                await Execute("source-items-exact-" + name, 0, true, passwords, ["--archive-source-list", exact]);
                await Reject(name + "-items-below", Descriptor(name + "-items-below", path, chain, new() { ["maximumEntries"] = count - 1 }), "leaf.txt");
            }
            if (item.TryGetProperty("listOnly", out var listOnly) && listOnly.GetBoolean()) continue;
            foreach (var entry in item.GetProperty("entries").EnumerateArray().Where(entry => !entry.GetProperty("directory").GetBoolean()))
            {
                var entryName = entry.GetProperty("path").GetString()!;
                var target = Path.Combine(work, name + "-" + Guid.NewGuid().ToString("N") + ".bin");
                await Execute("source-entry-" + name + "-" + entryName, 0, true, passwords, ["--archive-source-entry", descriptor, entryName, target]);
                check("source all entry bytes " + name + "/" + entryName, File.Exists(target)
                    && new FileInfo(target).Length == entry.GetProperty("size").GetInt64() && Hash(target) == entry.GetProperty("sha256").GetString(), "");
                products.Add(new { caseName = name, entry = entryName, path = target });
            }
            if (passwords is not null)
            {
                await Reject(name + "-no-password", descriptor, "leaf.txt");
                if (!passwords.StartsWith('\n'))
                    await Reject(name + "-wrong-first", descriptor, "leaf.txt", "wrong-password\ninner-source-fixture\n");
                await Reject(name + "-wrong-second", descriptor, "leaf.txt", "outer-source-fixture\nwrong-password\n");
                await Reject(name + "-password-eof", descriptor, "leaf.txt", "outer-source-fixture\n");
                await Reject(name + "-password-limit", descriptor, "leaf.txt", new string('x', 4097) + "\ninner-source-fixture\n");
            }
        }
        foreach (var name in new[] { "late-bad-sibling.zip", "bad-inner.zip", "unsupported-inner.zip", "depth-9.zip" })
            await Reject(name, Descriptor(name, Path.Combine(root, name), name == "depth-9.zip" ? Enumerable.Repeat("inner.zip", 9).ToArray() : ["inner.zip"]), "leaf.txt");

        var nestedPath = Path.Combine(root, "nested.zip");
        var normal = Descriptor("normal", nestedPath, ["inner.zip"]);
        await Reject("missing-container", Descriptor("missing-container", nestedPath, ["missing.zip"]), "leaf.txt");
        await Reject("directory-container", Descriptor("directory-container", Path.Combine(root, "leaf.zip"), ["folder"]), "leaf.txt");
        await Reject("missing-leaf", normal, "missing.txt", listFails: false);
        await Reject("directory-leaf", normal, "folder", listFails: false);
        var wrappedPath = Path.Combine(root, "wrapped-inner.zip");
        await Execute("source-shared-depth-exact", 0, true, null, ["--archive-source-list", Descriptor("depth-exact", wrappedPath, ["inner.zip.gz.bz2"], new() { ["maximumWrapperDepth"] = 3 })]);
        await Reject("shared-depth-below", Descriptor("depth-below", wrappedPath, ["inner.zip.gz.bz2"], new() { ["maximumWrapperDepth"] = 2 }), "leaf.txt");
        foreach (var limit in new[] { "maximumWorkBytes", "maximumPathCharacters", "maximumEntryBytes", "maximumInputBytes" })
            await Reject(limit, Descriptor(limit, nestedPath, ["inner.zip"], new() { [limit] = 1 }), "leaf.txt");
        await Reject("maximumOutputBytes", Descriptor("output-budget", nestedPath, ["inner.zip"], new() { ["maximumOutputBytes"] = 1 }), "leaf.txt", listFails: false);

        // 同サイズ・同mtimeの差替えでも、確定root SHAを使って拒否する。
        var swapped = Path.Combine(work, "swapped.zip"); File.Copy(Path.Combine(root, "root-a.zip"), swapped);
        var originalTime = File.GetLastWriteTimeUtc(swapped); var originalSize = new FileInfo(swapped).Length;
        var stale = Descriptor("stale-root", swapped, [], expectedSha: Hash(swapped));
        File.WriteAllBytes(swapped, File.ReadAllBytes(Path.Combine(root, "root-b.zip"))); File.SetLastWriteTimeUtc(swapped, originalTime);
        check("source root replacement keeps size and mtime", new FileInfo(swapped).Length == originalSize && File.GetLastWriteTimeUtc(swapped) == originalTime, "");
        await Reject("stale-root", stale, "same.txt");

        // descriptorのJSON・上限・chainを曖昧に解釈しない。
        var pathJson = JsonSerializer.Serialize(nestedPath);
        var invalid = new Dictionary<string, string>
        {
            ["unknown-property"] = "{\"rootPath\":" + pathJson + ",\"password\":\"must-not-execute\"}",
            ["duplicate-property"] = "{\"rootPath\":" + pathJson + ",\"rootPath\":" + pathJson + "}",
            ["bad-sha"] = "{\"rootPath\":" + pathJson + ",\"rootSha256\":\"not-sha\"}",
            ["unsafe-chain"] = "{\"rootPath\":" + pathJson + ",\"entryChain\":[\"../inner.zip\"]}",
            ["zero-limit"] = "{\"rootPath\":" + pathJson + ",\"limits\":{\"maximumEntries\":0}}",
            ["increase-limit"] = "{\"rootPath\":" + pathJson + ",\"limits\":{\"maximumWrapperDepth\":9}}",
            ["fractional-limit"] = "{\"rootPath\":" + pathJson + ",\"limits\":{\"maximumEntries\":1.5}}",
            ["unknown-limit"] = "{\"rootPath\":" + pathJson + ",\"limits\":{\"unknown\":1}}",
            ["duplicate-limit"] = "{\"rootPath\":" + pathJson + ",\"limits\":{\"maximumEntries\":2,\"maximumEntries\":3}}",
            ["not-object"] = "[]",
            ["oversized"] = new string(' ', 1024 * 1024 + 1),
        };
        foreach (var item in invalid)
        {
            var path = Path.Combine(work, item.Key + ".json"); File.WriteAllText(path, item.Value);
            await Reject(item.Key, path, "leaf.txt");
        }
        await VerifyRepackAndExtract();
        await VerifyProtectedOutputs();
        check("source originals preserved", originals.All(item => Hash(item.Key) == item.Value), "");
        check("source no output stage remains", !Directory.EnumerateFileSystemEntries(work, ".diffbeacon*", SearchOption.AllDirectories).Any(), "");
        var productsPath = Path.Combine(work, "products.json"); File.WriteAllText(productsPath, JsonSerializer.Serialize(products));
        var proofPath = Path.Combine(work, "independent-proof.json");
        var start = new ProcessStartInfo(python) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        // -Bは、固定入力のフォルダーへ__pycache__を作らないため。
        foreach (var argument in new[] { "-B", "-X", "utf8", Path.Combine(root, "verify_products.py"), "--proof", proofPath, "--products", productsPath }) start.ArgumentList.Add(argument);
        using var process = Process.Start(start)!;
        var stdoutTask = process.StandardOutput.ReadToEndAsync(); var stderrTask = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        await process.WaitForExitAsync(timeout.Token);
        File.WriteAllText(Path.Combine(work, "independent.stdout.txt"), await stdoutTask);
        File.WriteAllText(Path.Combine(work, "independent.stderr.txt"), await stderrTask);
        File.WriteAllText(Path.Combine(work, "independent.actual-exit.txt"), process.ExitCode.ToString());
        check("source independent fixed containers and all products", process.ExitCode == 0 && File.Exists(proofPath), await stderrTask);

        string Descriptor(string name, string rootPath, string[] chain, Dictionary<string, long>? limits = null, string? expectedSha = null)
        {
            var descriptor = Path.Combine(work, name + ".json");
            File.WriteAllText(descriptor, JsonSerializer.Serialize(new { rootPath = Path.GetRelativePath(work, rootPath).Replace('\\', '/'), entryChain = chain, rootSha256 = expectedSha ?? Hash(rootPath), limits = limits ?? new() }));
            return descriptor;
        }
        Task<CommandResult> Execute(string name, int exit, bool json, string? passwords, string[] arguments) => passwords is null
            ? run(name, exit, json, arguments) : runInput(name, exit, json, passwords, [.. arguments, "--password-stdin"]);
        async Task Reject(string name, string descriptor, string entry, string? passwords = null, bool listFails = true)
        {
            if (listFails)
            {
                var result = await Execute("source-reject-list-" + name, 2, false, passwords, ["--archive-source-list", descriptor]);
                check("source rejected list has no partial stdout " + name, result.Stdout.Length == 0 && result.Stderr.Length > 0, "");
            }
            var target = Path.Combine(work, "protected-" + Guid.NewGuid().ToString("N") + ".bin"); File.WriteAllText(target, "protected source output\r\n"); var before = Hash(target);
            var exported = await Execute("source-reject-entry-" + name, 2, false, passwords, ["--archive-source-entry", descriptor, entry, target]);
            check("source rejection preserves output " + name, Hash(target) == before && exported.Stdout.Length == 0, "");
        }
        void VerifyManifest(string name, JsonElement actual, JsonElement expected)
        {
            var entries = actual.GetProperty("entries").EnumerateArray().ToArray();
            check("source all manifest content " + name, entries.Length == expected.GetArrayLength() && expected.EnumerateArray().All(entry => entries.Any(item =>
                item.GetProperty("path").GetString() == entry.GetProperty("path").GetString()
                && item.GetProperty("directory").GetBoolean() == entry.GetProperty("directory").GetBoolean()
                && item.GetProperty("size").GetInt64() == entry.GetProperty("size").GetInt64()
                && item.GetProperty("sha256").GetString() == entry.GetProperty("sha256").GetString())), "independent Python fixed golden; no extra or lost entries");
        }
        async Task VerifyRepackAndExtract()
        {
            foreach (var name in new[] { "nested", "wrapped-inner", "depth-eight", "raw-tar", "two-passwords" })
            {
                var item = cases.Single(entry => entry.GetProperty("name").GetString() == name);
                var path = Path.Combine(root, item.GetProperty("file").GetString()!);
                var chain = item.GetProperty("chain").EnumerateArray().Select(entry => entry.GetString()!).ToArray();
                var descriptor = Descriptor("write-" + name, path, chain);
                var passwords = item.TryGetProperty("passwords", out var passwordJson)
                    ? string.Join('\n', passwordJson.EnumerateArray().Select(entry => entry.GetString())) + "\n" : null;
                foreach (var extension in new[] { "zip", "tar", "tar.gz", "tar.bz2" })
                {
                    var target = Path.Combine(work, "repack-" + name + "-" + Guid.NewGuid().ToString("N") + "." + extension);
                    var result = await Execute("source-repack-" + name + "-" + extension, 0, true, passwords, ["--archive-source-repack", descriptor, target]);
                    check("source repack published " + name + " " + extension, result.ExitCode == 0 && File.Exists(target), "");
                    products.Add(new { kind = "repack", caseName = name, path = target });
                }
                var directory = Path.Combine(work, "extract-" + name + "-" + Guid.NewGuid().ToString("N"));
                var extracted = await Execute("source-extract-" + name, 0, true, passwords, ["--archive-source-extract", descriptor, directory]);
                check("source extract published " + name, extracted.ExitCode == 0 && Directory.Exists(directory), "");
                products.Add(new { kind = "extract", caseName = name, path = directory });
            }

            var secretPath = Path.Combine(root, "two-passwords.zip");
            var secret = Descriptor("write-secret", secretPath, ["inner.zip"]);
            const string secretLines = "outer-source-fixture\ninner-source-fixture\n";
            var gzip = Path.Combine(work, "repack-single-" + Guid.NewGuid().ToString("N") + ".gz");
            await Execute("source-repack-gzip-name", 0, true, secretLines, ["--archive-source-repack", secret, gzip, "--output-gzip-name-code-page", "65001"]);
            products.Add(new { kind = "repack", caseName = "two-passwords", path = gzip });
            foreach (var (name, lines) in new[]
            {
                ("wrong-first", "wrong-password\ninner-source-fixture\n"), ("wrong-second", "outer-source-fixture\nwrong-password\n"),
                ("password-eof", "outer-source-fixture\n"), ("password-limit", new string('x', 4097) + "\ninner-source-fixture\n"),
            })
                await RejectWrite(name, secret, lines);
            await RejectWrite("no-password", secret);
            foreach (var name in new[] { "late-bad-sibling.zip", "bad-inner.zip", "unsupported-inner.zip", "depth-9.zip" })
                await RejectWrite(name, Descriptor("write-" + name, Path.Combine(root, name), name == "depth-9.zip" ? Enumerable.Repeat("inner.zip", 9).ToArray() : ["inner.zip"]));

            var nested = Path.Combine(root, "nested.zip");
            var decoded = cases.Single(entry => entry.GetProperty("name").GetString() == "nested").GetProperty("decodedBytes").GetInt64();
            await RejectWrite("decoded-below", Descriptor("write-decoded-below", nested, ["inner.zip"], new() { ["maximumDecodedBytes"] = decoded - 1 }));
            foreach (var limit in new[] { "maximumEntries", "maximumWorkBytes", "maximumPathCharacters", "maximumEntryBytes", "maximumInputBytes", "maximumOutputBytes" })
                await RejectWrite(limit, Descriptor("write-" + limit, nested, ["inner.zip"], new() { [limit] = 1 }));
            await RejectWrite("stale-root", Descriptor("write-stale", nested, ["inner.zip"], expectedSha: new string('0', 64)));

            // 複数entryは単一ファイル圧縮へ、gzip名指定はgzip以外の操作へ適用しない。
            var multiple = Descriptor("write-multiple", nested, ["inner.zip"]);
            foreach (var extension in new[] { "gz", "bz2", "unknown" })
                await RejectRepack("multiple-" + extension, multiple, extension);
            await RejectRepack("gzip-name-on-zip", secret, "zip", secretLines, "--output-gzip-name-code-page", "65001");
            await RejectRepack("gzip-name-on-tar-gz", secret, "tar.gz", secretLines, "--output-gzip-name-code-page", "65001");
            await RejectRepack("unknown-option", multiple, "zip", null, "--unknown");
            var unusedDirectory = Path.Combine(work, "unused-" + Guid.NewGuid().ToString("N"));
            await run("source-extract-reject-gzip-option", 2, false, ["--archive-source-extract", multiple, unusedDirectory, "--output-gzip-name-code-page", "65001"]);
            check("source extract option rejection creates nothing", !Directory.Exists(unusedDirectory), "");

            // 出力名がarchive形式でも、rootとdescriptorは上書きしない。
            var ownedRoot = Path.Combine(work, "write-protected-root.zip"); File.Copy(nested, ownedRoot);
            var archiveNamedDescriptor = Path.Combine(work, "write-protected-descriptor.zip");
            File.Copy(Descriptor("write-protected", ownedRoot, ["inner.zip"]), archiveNamedDescriptor);
            foreach (var target in new[] { ownedRoot, archiveNamedDescriptor })
            {
                var before = Hash(target);
                foreach (var command in new[] { "--archive-source-repack", "--archive-source-extract" })
                {
                    var result = await run("source-protect" + command + "-" + Path.GetFileName(target), 2, false, [command, archiveNamedDescriptor, target]);
                    check("source write preserves input " + command + " " + Path.GetFileName(target), Hash(target) == before && result.Stdout.Length == 0, result.Stderr);
                }
            }

            var existing = Path.Combine(work, "existing-extract"); Directory.CreateDirectory(existing);
            await run("source-extract-existing-empty", 2, false, ["--archive-source-extract", multiple, existing]);
            check("source existing empty extraction directory preserved", Directory.Exists(existing) && !Directory.EnumerateFileSystemEntries(existing).Any(), "");
            var sentinel = Path.Combine(existing, "sentinel.txt"); File.WriteAllText(sentinel, "existing extraction content"); var sentinelHash = Hash(sentinel);
            foreach (var target in new[] { existing, sentinel })
                await run("source-extract-existing-" + Path.GetFileName(target), 2, false, ["--archive-source-extract", multiple, target]);
            check("source existing extraction content preserved", Directory.GetFileSystemEntries(existing).Length == 1 && Hash(sentinel) == sentinelHash, "");

            var readonlyPath = Path.Combine(work, "readonly-repack.zip"); File.WriteAllText(readonlyPath, "readonly repack output"); var readonlyHash = Hash(readonlyPath);
            var attributes = File.GetAttributes(readonlyPath); File.SetAttributes(readonlyPath, attributes | FileAttributes.ReadOnly);
            try
            {
                await run("source-repack-readonly", 2, false, ["--archive-source-repack", multiple, readonlyPath]);
                check("source readonly repack output preserved", Hash(readonlyPath) == readonlyHash && File.GetAttributes(readonlyPath).HasFlag(FileAttributes.ReadOnly), "");
            }
            finally { File.SetAttributes(readonlyPath, attributes); }
        }
        // 再梱包は既存出力を保ち、展開は展開先を作らないことを両操作で確認する。
        async Task RejectWrite(string name, string descriptor, string? passwords = null)
        {
            await RejectRepack(name, descriptor, "zip", passwords);
            var directory = Path.Combine(work, "rejected-extract-" + Guid.NewGuid().ToString("N"));
            var result = await Execute("source-reject-extract-" + name, 2, false, passwords, ["--archive-source-extract", descriptor, directory]);
            check("source rejected extraction creates nothing " + name, !Directory.Exists(directory) && !File.Exists(directory) && result.Stdout.Length == 0 && result.Stderr.Length > 0, "");
            check("source rejected extraction hides password " + name, !result.Stderr.Contains("source-fixture", StringComparison.Ordinal), "");
        }
        async Task RejectRepack(string name, string descriptor, string extension, string? passwords = null, params string[] options)
        {
            var target = Path.Combine(work, "protected-repack-" + Guid.NewGuid().ToString("N") + "." + extension);
            File.WriteAllText(target, "protected repack output\r\n"); var before = Hash(target); var descriptorBefore = Hash(descriptor);
            var result = await Execute("source-reject-repack-" + name, 2, false, passwords, ["--archive-source-repack", descriptor, target, .. options]);
            check("source rejected repack preserves output " + name, Hash(target) == before && Hash(descriptor) == descriptorBefore && result.Stdout.Length == 0 && result.Stderr.Length > 0, "");
            check("source rejected repack hides password " + name, !result.Stderr.Contains("source-fixture", StringComparison.Ordinal), "");
        }
        async Task VerifyProtectedOutputs()
        {
            var ownedRoot = Path.Combine(work, "protected-root.zip"); File.Copy(nestedPath, ownedRoot);
            var descriptor = Descriptor("protected-input", ownedRoot, ["inner.zip"]);
            foreach (var target in new[] { ownedRoot, descriptor })
            {
                var before = Hash(target);
                await run("source-input-output-protection-" + Path.GetFileName(target), 2, false, ["--archive-source-entry", descriptor, "leaf.txt", target]);
                check("source physical input preserved " + Path.GetFileName(target), Hash(target) == before, "");
            }
            var readonlyPath = Path.Combine(work, "readonly.bin"); File.WriteAllText(readonlyPath, "readonly output"); var readonlyBefore = Hash(readonlyPath);
            var attributes = File.GetAttributes(readonlyPath); File.SetAttributes(readonlyPath, attributes | FileAttributes.ReadOnly);
            try
            {
                await run("source-readonly-output", 2, false, ["--archive-source-entry", normal, "leaf.txt", readonlyPath]);
                check("source readonly preserved", Hash(readonlyPath) == readonlyBefore && File.GetAttributes(readonlyPath).HasFlag(FileAttributes.ReadOnly), "");
            }
            finally { File.SetAttributes(readonlyPath, attributes); }
            // linkだけを小さいsibling rootへ分離し、通常のfull runを正規圧縮／清掃可能にする。
            var linkRoot = Path.GetFullPath(output).TrimEnd(Path.DirectorySeparatorChar) + "-source-links-" + Guid.NewGuid().ToString("N");
            Directory.CreateDirectory(linkRoot);
            var linkedRoot = Path.Combine(linkRoot, "protected.zip"); File.Copy(nestedPath, linkedRoot);
            var linkedDescriptor = Path.Combine(linkRoot, "descriptor.json");
            File.WriteAllText(linkedDescriptor, JsonSerializer.Serialize(new { rootPath = linkedRoot, entryChain = new[] { "inner.zip" } }));
            var link = Path.Combine(linkRoot, "output-link.bin"); var linkTarget = Path.Combine(linkRoot, "link-target.bin"); File.WriteAllText(linkTarget, "protected link target");
            try
            {
                File.CreateSymbolicLink(link, linkTarget); var before = Hash(linkTarget);
                await run("source-link-output", 2, false, ["--archive-source-entry", normal, "leaf.txt", link]);
                check("source linked output target preserved", Hash(linkTarget) == before && new FileInfo(link).LinkTarget == linkTarget, "owned run link retained for prescribed cleanup");
                var sourceLink = Path.Combine(linkRoot, "source-link.zip"); File.CreateSymbolicLink(sourceLink, linkedRoot);
                await Reject("linked-root", Descriptor("linked-root", sourceLink, ["inner.zip"]), "leaf.txt");
                var descriptorLink = Path.Combine(linkRoot, "descriptor-link.json"); File.CreateSymbolicLink(descriptorLink, linkedDescriptor);
                await Reject("linked-descriptor", descriptorLink, "leaf.txt");
                var repackLink = Path.Combine(linkRoot, "repack-link.zip"); File.CreateSymbolicLink(repackLink, linkTarget);
                await run("source-repack-link-output", 2, false, ["--archive-source-repack", normal, repackLink]);
                check("source linked repack output target preserved", Hash(linkTarget) == before && new FileInfo(repackLink).LinkTarget == linkTarget, "");
                var realDirectory = Path.Combine(linkRoot, "real-directory"); Directory.CreateDirectory(realDirectory);
                var directoryLink = Path.Combine(linkRoot, "directory-link"); Directory.CreateSymbolicLink(directoryLink, realDirectory);
                await run("source-extract-link-ancestor", 2, false, ["--archive-source-extract", normal, Path.Combine(directoryLink, "new")]);
                await run("source-extract-link-destination", 2, false, ["--archive-source-extract", normal, directoryLink]);
                await run("source-repack-link-ancestor", 2, false, ["--archive-source-repack", normal, Path.Combine(directoryLink, "new.zip")]);
                check("source linked directory remains empty", !Directory.EnumerateFileSystemEntries(realDirectory).Any()
                    && !Directory.EnumerateFileSystemEntries(linkRoot, ".diffbeacon*").Any(), "");
                var ledger = JsonSerializer.Serialize(new { linkRoot, items = new[] { new { path = link, target = linkTarget }, new { path = sourceLink, target = linkedRoot }, new { path = descriptorLink, target = linkedDescriptor },
                    new { path = repackLink, target = linkTarget }, new { path = directoryLink, target = realDirectory } }, mainRunContainsNoSourceLinks = true });
                File.WriteAllText(Path.Combine(work, "retained-links.json"), ledger); File.WriteAllText(Path.Combine(linkRoot, "retained-links.json"), ledger);
            }
            catch (Exception exception) when (exception is UnauthorizedAccessException or PlatformNotSupportedException)
            { skip("source links require platform permission", exception.Message); }
            catch (IOException exception) when (exception.HResult == unchecked((int)0x80070522))
            { skip("source links require Windows symbolic-link privilege", exception.Message); }
        }
    }
    private static string Hash(string path) { using var file = File.OpenRead(path); return Convert.ToHexString(SHA256.HashData(file)); }
}
