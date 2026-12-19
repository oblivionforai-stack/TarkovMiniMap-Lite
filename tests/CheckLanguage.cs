using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using TarkovMiniMap;

internal static class CheckLanguage
{
    static void Verify(bool condition, string test)
    {
        if (!condition) throw new Exception(test);
    }

    static ToolStripMenuItem LanguageMenu(ContextMenuStrip menu)
    {
        return menu.Items.OfType<ToolStripMenuItem>().SingleOrDefault(item => item.Text.Contains("Language /") || item.Text.Contains("/ Language"));
    }

    [STAThread]
    static int Main(string[] args)
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        bool chineseOnly = args[0] == "zh-only";
        string root = AppDomain.CurrentDomain.BaseDirectory;
        string temporary = Path.Combine(root, "test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temporary);
        string configPath = Path.Combine(temporary, "config.ini");
        Config config = Config.Load(configPath);
        Verify(config.Language == "system", "Old or missing config must follow the system");
        config.ScreenshotsDir = temporary;
        config.LogsDir = temporary;
        config.AutoDetectMap = false;
        Thread.CurrentThread.CurrentUICulture = CultureInfo.GetCultureInfo("en-US");
        var buildMenu = typeof(OverlayForm).GetMethod("BuildMenu", BindingFlags.Instance | BindingFlags.NonPublic);
        using (var form = new OverlayForm(config, MapSet.Load(root), configPath))
        {
            using (var menu = (ContextMenuStrip)buildMenu.Invoke(form, null))
            {
                Verify(menu.Items[0].Text.StartsWith(chineseOnly ? "显示/隐藏" : "Show/Hide"), "Initial menu uses correct language");
                var language = LanguageMenu(menu);
                Verify((language == null) == chineseOnly, "Language options match edition");
                if (!chineseOnly)
                {
                    Verify(((ToolStripMenuItem)language.DropDownItems[0]).Checked, "System default is selected");
                    language.DropDownItems[1].PerformClick();
                    Verify(Config.Load(configPath).Language == "zh-CN", "Chinese preference persisted");
                }
            }
            using (var menu = (ContextMenuStrip)buildMenu.Invoke(form, null))
            {
                Verify(menu.Items[0].Text.StartsWith("显示/隐藏"), "Chinese resources loaded");
                if (!chineseOnly) LanguageMenu(menu).DropDownItems[2].PerformClick();
            }
            var translated = new TaskItem { Name = "中文名称", En = "English quest", Trader = "", Map = "" };
            var original = new TaskItem { Name = "原文", Trader = "", Map = "" };
            Verify(translated.DisplayName == (chineseOnly ? "中文名称" : "English quest"), "Quest title uses available translation");
            Verify(original.DisplayName == "原文", "Missing translation keeps original quest title");
            string windowTitle = chineseOnly ? "任务查询" : "Quest Lookup";
            using (var tasks = new TaskForm(TaskDb.Load(Path.Combine(root, "tasks.tsv")), () => "", null, null))
            {
                Verify(tasks.Text.StartsWith(windowTitle), "Quest window language");
            }
            var assembly = typeof(OverlayForm).Assembly;
            var dataType = assembly.GetType("TarkovMiniMap.CollectionData", true);
            var collectionData = dataType.GetMethod("Load").Invoke(null, new object[] {root});
            var collectionType = assembly.GetType("TarkovMiniMap.CollectionForm", true);
            using (var collection = (Form)Activator.CreateInstance(collectionType, collectionData))
            {
                Verify(collection.Text.StartsWith(chineseOnly ? "物品收集" : "Item Collection"), "Collection window language");
            }

            if (!chineseOnly)
            {
                Verify(Config.Load(configPath).Language == "en", "English preference persisted");
                using (var menu = (ContextMenuStrip)buildMenu.Invoke(form, null))
                {
                    var language = LanguageMenu(menu);
                    Verify(((ToolStripMenuItem)language.DropDownItems[2]).Checked, "English override is selected");
                    Thread.CurrentThread.CurrentUICulture = CultureInfo.GetCultureInfo("zh-CN");
                    language.DropDownItems[0].PerformClick();
                }
                using (var menu = (ContextMenuStrip)buildMenu.Invoke(form, null))
                    Verify(menu.Items[0].Text.StartsWith("显示/隐藏"), "System mode resolves Chinese Windows language");
                Verify(Config.Load(configPath).Language == "system", "System preference persisted");
            }
            form.Close();
        }
        Console.WriteLine(chineseOnly ? "PASS Simplified Chinese" : "PASS Multilingual");
        return 0;
    }
}
