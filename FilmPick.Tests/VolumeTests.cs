using System.Security.Cryptography;

namespace FilmPick;

static class VolumeTests
{
    // 只在测试程序集替换卷能力。读取、校验、重命名、分级发布仍走真实文件句柄。
    public static MediaVolume? Profile;

    public static void Run(string area)
    {
        foreach (var type in new[] { DriveType.Removable, DriveType.Fixed })
        foreach (var name in new[] { "NTFS", "exFAT", "FAT32", "FAT", "ReFS" })
        {
            var volume = MediaVolume.Validate(type, name, 1, name == "NTFS" ? 0x40000u : 0);
            Check(volume.Fat == (name is "exFAT" or "FAT32" or "FAT"), "volume family");
            Check(volume.HasStreams == (name == "NTFS"), "volume stream flag");
            if (type == DriveType.Fixed && name == "NTFS")
                Check(volume.StoreKey(area) == area, "old store path");
            else
                Check(volume.StoreKey(area) != (volume with { Serial = 2 }).StoreKey(area), "separate cards");
        }
        foreach (var (type, format) in new[] { (DriveType.Network, "NTFS"), (DriveType.CDRom, "FAT32"), (DriveType.Fixed, "RAW") })
        {
            try { MediaVolume.Validate(type, format, 0, 0); throw new Exception("unsupported volume accepted"); }
            catch (IOException) { }
        }

        try
        {
            foreach (var name in new[] { "exFAT", "FAT32", "FAT", "ReFS", "NTFS" })
            {
                Profile = MediaVolume.Validate(DriveType.Removable, name, 0, name == "NTFS" ? 0x40000u : 0);
                var folder = Directory.CreateDirectory(Path.Combine(area, "card-" + name)).FullName;
                var video = Path.Combine(folder, "航拍.mp4");
                File.WriteAllText(video, "video");
                File.WriteAllText(Path.ChangeExtension(video, "SRT"), "subtitle");
                File.WriteAllText(Path.ChangeExtension(video, "LRF"), "proxy");
                var scan = Catalog.Scan(Paths.Root(folder), true);
                var store = new Store(scan.Volume.StoreKey(folder), area);
                var file = scan.Files["航拍.mp4"];
                var session = new Session();
                session.Marks[file.Relative] = new(Mark.Pick, file.Stamp);
                session.Ratings[file.Relative] = new(5, file.Stamp);
                store.Write("session", session);
                var restored = store.Read<Session>("session");
                Catalog.Scan(folder, true).Reconcile(restored);
                Check(restored.Marks.Count == 1 && restored.Ratings.Count == 1, "card session");
                var job = new Archive(folder, store);
                var groups = job.Plan(scan, restored);
                Check(groups.Single().Members.Length == 3, "card sidecars");
                var changedCard = scan.Volume with { Serial = scan.Volume.Serial ^ 1 };
                var staleJob = new Archive(folder, store, changedCard);
                try { staleJob.Run(groups); throw new Exception("changed card accepted"); }
                catch (IOException ex) when (ex.Message.Contains("磁盘已更换")) { }
                Check(!Directory.Exists(Paths.TargetRoot(folder, Mark.Pick)), "wrong volume must not create folders");
                Check(new Store(changedCard.StoreKey(folder), area).Read<Session>("session").Marks.Count == 0,
                    "same drive letter with different card cannot inherit marks");
                var result = job.Run(groups);
                Check(result.Completed == 1, name + " " + string.Join(" ", result.Issues));
                Check(job.Run(groups).Unchanged == 1, "repeat archive");
                var destination = job.Destination(Mark.Pick, file.Relative);
                File.WriteAllText(destination, "other");
                Check(job.Run(groups).Conflicts == 1 && File.ReadAllText(video) == "video" &&
                    File.ReadAllText(destination) == "other", "card conflict");
                if (scan.Volume.Fat) CheckGrade(folder);
            }
        }
        finally { Profile = null; }
        Console.WriteLine("PASS: simulated storage profiles, removable media, session isolation, archive, conflicts and FAT grade recovery.");
    }

    private static void CheckGrade(string root)
    {
        var path = Path.Combine(root, "sample.xmp");
        File.WriteAllText(path, "old");
        var original = NativeFiles.Inspect(path)!;
        var target = new GradeTarget("sample.xmp", original);
        var plan = new GradePlan([new("sample.xmp", original)], [target]);
        var id = Guid.NewGuid();
        var work = Directory.CreateDirectory(Path.Combine(root, ".filmpick-grade-" + id.ToString("N"))).FullName;
        var stage = Path.Combine(work, "0.xmp");
        File.WriteAllText(stage, "new");
        var writer = new GradeWriter(root);
        var change = new GradeChange(4);
        var item = new GradeStage(target, NativeFiles.Inspect(stage)!, Digest(stage), Digest(path), true);
        var transaction = new GradeTransaction(id, change, [item]);
        var pending = new GradeOutbox();
        pending.Entries["sample.xmp"] = new(change, original, plan, transaction);
        // 独立复制使备份与原始目录项的编号不同。
        var backup = Path.Combine(work, "0.backup");
        File.WriteAllText(backup, "bad");
        File.Move(path, path + ".kept");
        writer.RecoverOriginalNames(pending);
        Check(!File.Exists(path), "foreign backup retained");
        File.WriteAllText(backup, "old");
        writer.RecoverOriginalNames(pending);
        Check(File.ReadAllText(path) == "old", "recover original content");
        File.Move(stage, path + ".ready");
        File.Copy(path + ".ready", path, true);
        writer.RecoverOriginalNames(pending);
        Check(transaction.Staged[0].File == NativeFiles.Inspect(path), "rebind renamed item");
        Check(writer.Publish(plan, transaction).Single().Relative == "sample.xmp", "repeat grade publication");

        var before = NativeFiles.Inspect(path)!;
        var nextTarget = new GradeTarget("sample.xmp", before);
        var nextPlan = new GradePlan([new("sample.xmp", before)], [nextTarget]);
        var nextId = Guid.NewGuid();
        var nextFolder = Directory.CreateDirectory(Path.Combine(root, ".filmpick-grade-" + nextId.ToString("N"))).FullName;
        var ready = Path.Combine(nextFolder, "0.xmp");
        File.WriteAllText(ready, "updated");
        var nextItem = new GradeStage(nextTarget, NativeFiles.Inspect(ready)!, Digest(ready), Digest(path), true);
        var next = new GradeTransaction(nextId, change, [nextItem]);
        writer.Publish(nextPlan, next);
        Check(File.ReadAllText(path) == "updated" && File.ReadAllText(Path.Combine(nextFolder, "0.backup")) == "new",
            "publish and preserve backup");
    }

    private static string Digest(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));

    private static void Check(bool pass, string label)
    {
        if (!pass) throw new Exception("FAIL: " + label);
    }
}
