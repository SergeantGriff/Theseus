using System.Collections.Generic;
using System.Diagnostics;
using Theseus.Core.Backups;

namespace Theseus.Tests;

/// <summary>
/// Checks for turning raw setting ids into readable names.
/// </summary>
internal static class SettingNamesTests
{
    public static void Run()
    {
        Checks.Section("Tidying raw setting names");

        Checks.That(
            "camel case, snake case, kebab case and short forms are split",
            SettingNames.Tidy("rainVolume") == "Rain volume"
                && SettingNames.Tidy("RenderDistance") == "Render distance"
                && SettingNames.Tidy("enable_fog") == "Enable fog"
                && SettingNames.Tidy("gui-scale") == "GUI scale"
                && SettingNames.Tidy("maxFps2D") == "Max FPS 2D"
                && SettingNames.Tidy("max_fps_2d") == "Max FPS 2D"
                && SettingNames.Tidy("enableVsync") == "Enable VSync",
            SettingNames.Tidy("maxFps2D"));

        Checks.That(
            "a very general last part keeps the part before it",
            SettingNames.Tidy("weather.enabled") == "Weather: enabled"
                && SettingNames.Tidy("renderDistance.value") == "Render distance: value"
                && SettingNames.Tidy("enabled") == "Enabled");

        string longName = new string('a', 4000) + "Volume";
        bool oddOk = true;
        try
        {
            oddOk = SettingNames.Tidy("") == ""
                && SettingNames.Tidy(".") == ""
                && SettingNames.Tidy("...") == ""
                && SettingNames.Tidy("a..b") == "B"
                && SettingNames.Tidy(longName).Length > 0
                && SettingNames.Find(null!, null!, null!) == "";
        }
        catch
        {
            oddOk = false;
        }

        Checks.That("blank, dotted and very long names do not throw", oddOk);

        Checks.Section("Minecraft's own options");

        var empty = new Dictionary<string, string>();
        var gammaFile = new Dictionary<string, string>
        {
            ["config.minecraft.option.gamma"] = "Light",
        };
        var gammaClash = new Dictionary<string, string>
        {
            ["config.a.option.gamma"] = "Light",
            ["config.b.option.gamma"] = "Glow",
        };
        Checks.That(
            "vanilla options use fixed names, and another mod does not",
            SettingNames.Find("minecraft", "renderDistance", empty) == "Render distance"
                && SettingNames.Find("minecraft", "simulationDistance", empty) == "Simulation distance"
                && SettingNames.Find("minecraft", "maxFps", empty) == "Max framerate"
                && SettingNames.Find("minecraft", "fov", empty) == "FOV"
                && SettingNames.Find("minecraft", "gamma", empty) == "Brightness"
                && SettingNames.Find("minecraft", "guiScale", empty) == "GUI scale"
                && SettingNames.Find("minecraft", "enableVsync", empty) == "VSync"
                && SettingNames.Find("minecraft", "mouseSensitivity", empty) == "Mouse sensitivity"
                && SettingNames.Find("minecraft", "soundCategory_master", empty) == "Master volume"
                && SettingNames.Find("minecraft", "soundCategory_music", empty) == "Music volume"
                && SettingNames.Find("minecraft", "soundCategory_hostile", empty) == "Hostile volume"
                && SettingNames.Find("minecraft", "key_key.forward", empty) == "Key: forward"
                && SettingNames.Find("minecraft", "key_key.toggleGui", empty) == "Key: toggle GUI"
                && SettingNames.Find("minecraft", "graphicsMode", empty) == "Graphics"
                && SettingNames.Find("minecraft", "lang", empty) == "Language"
                && SettingNames.Find("minecraft", "fullscreen", empty) == "Fullscreen"
                && SettingNames.Find("minecraft", "entityShadows", empty) == "Entity shadows"
                && SettingNames.Find("minecraft", "renderClouds", empty) == "Clouds"
                && SettingNames.Find("minecraft", "ao", empty) == "Smooth lighting"
                && SettingNames.Find("minecraft", "mipmapLevels", empty) == "Mipmap levels"
                && SettingNames.Find("minecraft", "particles", empty) == "Particles"
                && SettingNames.Find("minecraft", "resourcePacks", empty) == "Resource packs"
                && SettingNames.Find("other", "maxFps", empty) == "Max FPS"
                && SettingNames.Find("other", "gamma", empty) == "Gamma"
                && SettingNames.Find("minecraft", "gamma", gammaFile) == "Light"
                && SettingNames.Find("minecraft", "gamma", gammaClash) == "Brightness");

        Checks.Section("Names from the language file");

        var sample = new Dictionary<string, string>
        {
            ["config.weathermod.option.rainVolume"] = "Rain sound volume",
            ["text.autoconfig.weathermod.option.weather.rainVolume"] = "Rain sound volume",
            ["config.weathermod.option.rainVolume.tooltip"] = "How loud the rain is when it falls on the roof",
            ["sodium.options.view_distance.name"] = "Render distance",
            ["config.mod.option.view_distance.title"] = "Render distance",
            ["config.mod.option.view_distance.label"] = "Render distance",
            ["config.mod.option.view_distance.text"] = "Render distance",
            ["block.weathermod.puddle"] = "Not a setting",
        };
        Checks.That(
            "a full path match in the mod file is used, and a tooltip is not",
            SettingNames.Find("weathermod", "weather.rainVolume", sample) == "Rain sound volume");

        Checks.That(
            "a trailing name, title, label or text is skipped",
            SettingNames.Find("sodium", "view_distance", sample) == "Render distance"
                && SettingNames.Find("sodium", "viewDistance", new Dictionary<string, string>
                {
                    ["sodium.options.view_distance.title"] = "Render distance",
                }) == "Render distance"
                && SettingNames.Find("sodium", "viewDistance", new Dictionary<string, string>
                {
                    ["sodium.options.view_distance.label"] = "Render distance",
                }) == "Render distance"
                && SettingNames.Find("sodium", "viewDistance", new Dictionary<string, string>
                {
                    ["sodium.options.view_distance.text"] = "Render distance",
                }) == "Render distance");

        var both = new Dictionary<string, string>
        {
            ["config.mod.option.rainVolume"] = "Weak name",
            ["config.mod.option.weather.rainVolume"] = "Strong name",
        };
        Checks.That(
            "a full path match wins over a last-part match",
            SettingNames.Find("m", "weather.rainVolume", both) == "Strong name");

        var folded = new Dictionary<string, string>
        {
            ["config.mod.option.rain-volume"] = "Rain sound volume",
        };
        Checks.That(
            "matching ignores case, underscores, dashes and spaces",
            SettingNames.Find("m", "weather.rain_volume", folded) == "Rain sound volume"
                && SettingNames.Find("m", "Rain Volume", folded) == "Rain sound volume");

        var banned = new Dictionary<string, string>
        {
            ["weathermod.rainVolume"] = "Should not use",
            ["block.mod.option.beta"] = "Nope",
            ["item.mod.option.beta"] = "Nope",
            ["entity.mod.option.beta"] = "Nope",
            ["biome.mod.option.beta"] = "Nope",
            ["sound.mod.option.beta"] = "Nope",
            ["sounds.mod.option.beta"] = "Nope",
            ["subtitles.mod.option.beta"] = "Nope",
            ["key.mod.option.beta"] = "Nope",
            ["effect.mod.option.beta"] = "Nope",
            ["enchantment.mod.option.beta"] = "Nope",
            ["advancement.mod.option.beta"] = "Nope",
            ["advancements.mod.option.beta"] = "Nope",
            ["itemGroup.mod.option.beta"] = "Nope",
            ["death.mod.option.beta"] = "Nope",
            ["stat.mod.option.beta"] = "Nope",
            ["tag.mod.option.beta"] = "Nope",
        };
        Checks.That(
            "keys that are not settings, including block and item keys, are ignored",
            SettingNames.Find("weathermod", "puddle", sample) == "Puddle"
                && SettingNames.Find("m", "rainVolume", banned) == "Rain volume"
                && SettingNames.Find("m", "beta", banned) == "Beta");

        var hidden = new Dictionary<string, string>
        {
            ["config.m.option.alpha.tooltip"] = "Tip",
            ["config.m.option.alpha.desc"] = "Desc",
            ["config.m.option.alpha.description"] = "Description",
            ["config.m.option.alpha.hint"] = "Hint",
            ["config.m.option.alpha.info"] = "Info",
            ["config.m.option.alpha.comment"] = "Comment",
            ["config.m.option.alpha.warning"] = "Warning",
            ["config.m.option.alpha.error"] = "Error",
            ["config.m.option.alpha.@Tooltip"] = "At",
            ["config.m.option.alphaExtraTooltip"] = "Ending",
        };
        Checks.That(
            "tooltips, descriptions and similar endings are never the name",
            SettingNames.Find("m", "alpha", hidden) == "Alpha");

        var skipped = new Dictionary<string, string>
        {
            ["config.m.option.wide"] = new string('z', 61),
            ["config.m.option.slot"] = "Slot %d",
            ["config.m.option.named"] = "Name %s",
            ["config.m.option.blank"] = "   ",
            ["config.m.option.empty"] = "",
        };
        Checks.That(
            "empty texts, texts over 60 characters and placeholders are skipped",
            SettingNames.Find("m", "wide", skipped) == "Wide"
                && SettingNames.Find("m", "slot", skipped) == "Slot"
                && SettingNames.Find("m", "named", skipped) == "Named"
                && SettingNames.Find("m", "blank", skipped) == "Blank"
                && SettingNames.Find("m", "empty", skipped) == "Empty");

        var colored = new Dictionary<string, string>
        {
            ["config.a.option.gamma"] = "§aBrightness: ",
            ["yacl.mod.gamma"] = "  Brightness  ",
        };
        Checks.That(
            "color codes, surrounding spaces and a trailing colon still count as the same name",
            SettingNames.Find("m", "gamma", colored) == "Brightness");

        var clash = new Dictionary<string, string>
        {
            ["config.a.option.weather.rainVolume"] = "Rain sound volume",
            ["config.b.option.weather.rainVolume"] = "Storm volume",
        };
        Checks.That(
            "disagreeing matches are not guessed",
            SettingNames.Find("m", "weather.rainVolume", clash) == "Rain volume");

        var vagueNo = new Dictionary<string, string>
        {
            ["config.mod.option.enabled"] = "On",
        };
        var vagueYes = new Dictionary<string, string>
        {
            ["config.weather.option.enabled"] = "Raining",
        };
        var oneWord = new Dictionary<string, string>
        {
            ["config.mod.option.enabled"] = "On",
        };
        var markers = new Dictionary<string, string>
        {
            ["mod.config.leaf"] = "From config",
            ["mod.option.leaf2"] = "From option",
            ["mod.setting.leaf3"] = "From setting",
            ["mod.gui.leaf4"] = "From gui",
            ["mod.screen.leaf5"] = "From screen",
            ["mod.menu.leaf6"] = "From menu",
            ["midnightconfig.mod.leaf7"] = "From midnight",
            ["cloth.mod.leaf8"] = "From cloth",
            ["yacl.mod.leaf9"] = "From yacl",
            ["text.autoconfig.mod.leaf10"] = "From auto",
        };
        Checks.That(
            "a vague last part is used only when the key also has the part before it",
            SettingNames.Find("m", "weather.enabled", vagueNo) == "Weather: enabled"
                && SettingNames.Find("m", "weather.enabled", vagueYes) == "Raining"
                && SettingNames.Find("m", "enabled", oneWord) == "On"
                && SettingNames.Find("m", "leaf", markers) == "From config"
                && SettingNames.Find("m", "leaf4", markers) == "From gui"
                && SettingNames.Find("m", "leaf7", markers) == "From midnight"
                && SettingNames.Find("m", "leaf8", markers) == "From cloth"
                && SettingNames.Find("m", "leaf10", markers) == "From auto");

        var first = new Dictionary<string, string> { ["config.m.option.leaf"] = "One" };
        var second = new Dictionary<string, string> { ["config.m.option.leaf"] = "Two" };
        Checks.That(
            "each language file is remembered on its own",
            SettingNames.Find("m", "leaf", first) == "One"
                && SettingNames.Find("m", "leaf", second) == "Two");

        Checks.Section("Speed");

        var large = new Dictionary<string, string>(20000);
        for (int i = 0; i < 20000; i++)
        {
            large["text.autoconfig.mod.option.n" + i + ".opt" + (i % 2000)] = "Choice " + (i % 4);
        }

        var watch = Stopwatch.StartNew();
        for (int i = 0; i < 2000; i++)
        {
            SettingNames.Find("bench", "cat.opt" + i, large);
        }

        watch.Stop();
        Checks.That(
            "two thousand lookups in a language file of twenty thousand keys finish quickly",
            watch.ElapsedMilliseconds < 1000,
            watch.ElapsedMilliseconds + " ms");
    }
}
