using Theseus.Core.Guarding;
using Theseus.Core.Scanning;
using Theseus.Opener;

namespace Theseus.Tests;

/// <summary>Stage 5: what updates can suddenly do, mods that look like quarantined ones, and trying out new rules.</summary>
internal static class LearningTests
{
    public static void Run(string work)
    {
        Abilities();
        Updates(work);
        UpdateFirst(work);
        Dna(work);
        Trial(work);
    }

    private static ClassFile Code(string[] uses, params string[] texts) => new() { Name = "a/B", Texts = texts, UsedClasses = [], Calls = [], Uses = uses };

    private static void Abilities()
    {
        Checks.Section("What code can do");
        (Ability Ability, ClassFile Code)[] yes =
        [
            (Ability.Internet, Code(["java/net/URL.openStream()Ljava/io/InputStream;"])), (Ability.StartPrograms, Code(["java/lang/Runtime.exec(Ljava/lang/String;)Ljava/lang/Process;"])),
            (Ability.LoadCode, Code(["a/Loader.defineClass(Ljava/lang/String;[BII)Ljava/lang/Class;"])), (Ability.NativeCode, Code(["java/lang/System.loadLibrary(Ljava/lang/String;)V"])),
            (Ability.LoginToken, Code(["net/minecraft/class_320.method_1674()Ljava/lang/String;"])), (Ability.TypeCommands, Code(["net/minecraft/class_634.method_45730(Ljava/lang/String;)Z"])),
            (Ability.ScreenOrKeys, Code(["java/awt/Robot.createScreenCapture(Ljava/awt/Rectangle;)Ljava/awt/image/BufferedImage;"])), (Ability.Clipboard, Code(["net/minecraft/class_309.method_1460()Ljava/lang/String;"])),
            (Ability.Unscramble, Code(["javax/crypto/Cipher.doFinal([B)[B"])), (Ability.ChangeMods, Code(["java/util/zip/ZipOutputStream.<init>(Ljava/io/OutputStream;)V"])),
            (Ability.ChangeMods, Code(["java/nio/file/FileSystems.newFileSystem(Ljava/nio/file/Path;)Ljava/nio/file/FileSystem;"])), (Ability.OtherAppsFolders, Code([], @"C:\AppData\x")),
            (Ability.GiveOperator, Code(["net/minecraft/class_3324.method_14582(Lnet/minecraft/class_11560;)V"])), (Ability.GiveOperator, Code([], "/op Steve")), (Ability.GiveOperator, Code([], "op ")), (Ability.GiveOperator, Code([], "op Steve"))
        ];
        HashSet<Ability> Of(ClassFile code)
        {
            var found = new HashSet<Ability>();
            Opener.Abilities.Find(code, found);
            return found;
        }

        var wrong = yes.Where(y => !Of(y.Code).SetEquals([y.Ability])).Select(y => y.Ability).ToList();
        Checks.That("all 12 abilities are found, each by itself", wrong.Count == 0 && yes.Select(y => y.Ability).Distinct().Count() == 12, string.Join(", ", wrong));
        Checks.That("things that only look like one aren't", Of(Code(["java/net/URI.create(Ljava/lang/String;)Ljava/net/URI;", "a/B.getAccessTokenLjava/lang/String;", "java/lang/Runtime.availableProcessors()I"], "op", "option", "stop it", "op codes are fun", "/options")).Count == 0);
    }

    private static void Updates(string work)
    {
        Checks.Section("Update check");
        using (var pc = new TestPc(work))
        {
            pc.Put("map-1.jar", "gives=map v=1 can=Clipboard host=a.example");
            pc.Run();
            pc.Put("map-2.jar", "gives=map v=2 can=Clipboard host=b.example");
            pc.Run();
            Checks.That("an update that can't do anything new goes in without a word", pc.InMods is ["map-1.jar", "map-2.jar"] && pc.Notices.Length == 0, pc.State);
            pc.Put("map-3.jar", "gives=map v=3 can=Clipboard can=Internet host=b.example host=c.example");
            pc.Run();
            var news = pc.Notices.FirstOrDefault();
            Checks.That("one that can suddenly go online is held, and the user sees what's new", pc.InMods.Contains("map-3.jar.disabled") && pc.InQuarantine.Length == 0
                && news is { Kind: NoticeKind.NewAbility } && news.Facts["New"] == "Internet" && news.Facts["Connects"] == "c.example" && news.Facts["Version"] == "3" && news.Facts["Before"] is "1" or "2", pc.State);
            pc.Start();
            pc.Run();
            Checks.That("it stays held after a restart, and after scanning everything again", Again(pc) && pc.InMods.Contains("map-3.jar.disabled") && pc.Told.Count(n => n.Kind == NoticeKind.NewAbility) == 1, pc.State);
            pc.Keeper.UseAnyway(news!.Key);
            pc.Run();
            pc.Put("map-4.jar", "gives=map v=4 can=Internet");
            pc.Run();
            Checks.That("the user can let it in, and the next version isn't asked about again", pc.InMods.Contains("map-3.jar") && pc.InMods.Contains("map-4.jar") && pc.Notices.Length == 0, pc.State);
            pc.Put("bad.jar", "gives=map v=5 can=LoginToken DANGEROUS");
            pc.Put("other.jar", "gives=other v=1 can=LoginToken");
            pc.Run();
            Checks.That("a dangerous update is quarantined, not just held, and a new mod isn't an update", pc.InQuarantine is [{ Name: "bad.jar" }] && pc.InMods.Contains("other.jar") && !pc.Notices.Any(n => n.Kind == NoticeKind.NewAbility), pc.State);
            pc.Put("map-6.jar", "gives=map v=6 can=LoginToken");
            pc.Run();
            Checks.That("what a quarantined version could do doesn't count", pc.InMods.Contains("map-6.jar.disabled"), pc.State);
        }

        using (var pc = new TestPc(work))
        {
            pc.Put("one.jar", "gives=one v=1");
            pc.Put("two.jar", "gives=two v=1 lib=net/Internet");
            pc.Run();
            pc.Put("one-2.jar", "gives=one v=2 lib=net/Internet");
            pc.Run();
            Checks.That("a library that the user's other mods use too is nothing new", pc.InMods.Contains("one-2.jar"), pc.State);
            pc.Put("one-3.jar", "gives=one v=3 lib=evil/StartPrograms");
            pc.Run();
            Checks.That("one that nobody knows, with something new, is held", pc.InMods.Contains("one-3.jar.disabled") && pc.Notices.FirstOrDefault()?.Facts["Libraries"] == "evil: StartPrograms", pc.State);
        }

        using (var pc = new TestPc(work, installed: false))
        {
            pc.Put("map-1.jar", "gives=map v=1");
            pc.Reader.Go.Reset();
            pc.Start();
            pc.Clock.Now += TimeSpan.FromSeconds(2);
            pc.Keeper.Step();
            pc.Put("map-2.jar", "gives=map v=2 can=Internet");
            pc.Clock.Now += TimeSpan.FromSeconds(2);
            pc.Keeper.LookNow();
            pc.Keeper.Step();
            pc.Clock.Now += TimeSpan.FromSeconds(2);
            pc.Keeper.LookNow();
            pc.Keeper.Step();
            pc.Reader.Go.Set();
            pc.Run();
            Checks.That("it also works when the update comes during the very first scan", pc.InMods.Contains("map-1.jar") && pc.InMods.Contains("map-2.jar.disabled"), pc.State);
        }
    }

    private static void UpdateFirst(string work)
    {
        using var pc = new TestPc(work, installed: false);
        pc.Put("map-1.jar", "gives=map v=1");
        pc.Put("slow.jar", "gives=slow v=1");
        pc.Reader.Go.Reset();
        pc.Start();
        pc.Clock.Now += TimeSpan.FromSeconds(2);
        pc.Keeper.Step(); // one of them is being read now, and both wait
        pc.Put("map-2.jar", "gives=map v=2 can=Internet");
        for (int i = 0; i < 3; i++)
        {
            pc.Clock.Now += TimeSpan.FromSeconds(2);
            pc.Keeper.LookNow();
            pc.Keeper.Step();
        }

        pc.Reader.Go.Set();
        pc.Run(20);
        Checks.That("and when the update passes its scans before the old version was read", pc.InMods.Contains("map-1.jar") && pc.InMods.Contains("map-2.jar.disabled") && pc.Notices.Any(n => n.Kind == NoticeKind.NewAbility), pc.State);
    }

    private static bool Again(TestPc pc)
    {
        pc.Keeper.FullScan();
        pc.Run();
        return true;
    }

    private static void Dna(string work)
    {
        Checks.Section("Mod DNA");
        using var pc = new TestPc(work);
        pc.Put("clean.jar", "gives=clean code=shared");
        pc.Run();
        pc.Put("bad.jar", "DANGEROUS code=shared-virus");
        pc.Run();
        pc.Put("neighbor.jar", "gives=n code=shared-own-more");
        pc.Put("renamed.jar", "gives=r code=virus-x-y");
        pc.Put("bit.jar", "gives=b code=x-y-z");
        pc.Run();
        KnownMod Of(string name) => pc.Keeper.Show((m, _, _) => m.Mods.Values.First(k => k.Record.Name == name));
        Checks.That("malware under a new name is recognized by its code, and that's one weak flag", pc.InQuarantine is [{ Name: "bad.jar" }] && Of("renamed.jar").Record.LooksLike == "bad.jar" && pc.InMods.Contains("renamed.jar")
            && pc.Notices.Any(n => n.Kind == NoticeKind.Suspicious && n.Mods.Contains(Of("renamed.jar").Record.Sha256)), pc.State);
        Checks.That("code that clean mods use too says nothing", Of("neighbor.jar").Record.LooksLike == "" && Of("bit.jar").Record.LooksLike == "", pc.State);
        pc.Start();
        string shapes = Path.Combine(pc.Data, "shapes", Of("clean.jar").Record.Sha256);
        byte[] changed = File.ReadAllBytes(shapes);
        changed[^1] ^= 1;
        File.WriteAllBytes(shapes, changed);
        pc.Put("late.jar", "gives=l code=virus");
        pc.Run();
        Checks.That("it's remembered after a restart, and a damaged file does no harm", Of("late.jar").Record.LooksLike == "bad.jar", pc.State);
        pc.Keeper.Restore(pc.InQuarantine[0].Id);
        pc.Run();
        pc.Put("last.jar", "gives=z code=virus-z");
        pc.Run();
        Checks.That("when the user restores the mod, its code isn't a clue any more", Of("late.jar").Record.LooksLike == "" && Of("last.jar").Record.LooksLike == "", pc.State);
    }

    private static void Trial(string work)
    {
        Checks.Section("Rule trial");
        using var pc = new TestPc(work);
        pc.Put("fine.jar", "gives=f curl");
        pc.Put("fine too.jar", "gives=g curl more");
        pc.Put("other.jar", "gives=o");
        pc.Run();
        pc.Keeper.Dispose();
        (pc.Reader.NewRule, pc.Reader.RulesVersion) = ("curl", "2");
        int reads = pc.Reader.Reads;
        pc.Put("new.jar", "gives=n curl new");
        pc.Put("bad.jar", "DANGEROUS");
        pc.Start();
        pc.Run(20);
        Checks.That("a new rule that flags mods that were fine yesterday quarantines none of them", pc.InMods.Contains("fine.jar") && pc.InMods.Contains("fine too.jar") && pc.Reader.Reads - reads == 5, pc.State);
        Checks.That("and the user is warned", pc.Notices.Count(n => n.Kind == NoticeKind.Suspicious) >= 2, pc.State);
        Checks.That("in a new mod it can only warn too, while the other rules still quarantine", pc.InMods.Contains("new.jar") && pc.InQuarantine is [{ Name: "bad.jar" }], pc.State);
        pc.Keeper.UseAnyway(TestPc.Sha("gives=f curl"));
        pc.Run();
        pc.Put("new 2.jar", "gives=p curl 2");
        pc.Run();
        Checks.That("it still only warns while there's a mod to decide about", pc.InMods.Contains("new 2.jar"), pc.State);
        pc.Keeper.QuarantineNow(TestPc.Sha("gives=g curl more"));
        pc.Run();
        Checks.That("once the user decided about all of them, it counts fully", pc.InMods.Contains("fine.jar") && pc.InQuarantine.Any(q => q.Name == "fine too.jar") && pc.InQuarantine.Any(q => q.Name == "new.jar") && pc.InQuarantine.Any(q => q.Name == "new 2.jar"), pc.State);

        using var second = new TestPc(work);
        second.Put("fine.jar", "gives=f curl");
        second.Run();
        second.Keeper.Dispose();
        (second.Reader.NewRule, second.Reader.RulesVersion) = ("curl", "2");
        second.Start();
        second.Run();
        second.Keeper.Dispose();
        (second.Reader.NewRule, second.Reader.NewRuleName, second.Reader.RulesVersion) = ("curl", "another-rule", "2b");
        second.Start();
        second.Run();
        Checks.That("when another new rule flags the same mod, that one goes on trial too", second.InMods is ["fine.jar"] && second.Keeper.Show((m, _, _) => string.Join(",", m.Trial.Keys)) == "another-rule", second.State);
        second.Keeper.Dispose();
        (second.Reader.NewRule, second.Reader.RulesVersion) = (null, "3");
        second.Start();
        second.Run();
        Checks.That("when the next version of the rules is right again, the trial ends by itself", second.Keeper.Show((m, _, _) => m.Trial.Count) == 0 && second.InMods is ["fine.jar"], second.State);
    }
}
