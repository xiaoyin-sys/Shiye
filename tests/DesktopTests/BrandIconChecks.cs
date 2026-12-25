using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Shiye;
using Shiye.Core;

static partial class Program
{
    static void CheckBrandIcons()
    {
        win.Close(); Flush();
        string directory = Path.Combine(folder, "brand-icons");
        var brands = new (string Name, string Key, string Host)[]
        {
            ("阿里云", "aliyun", "www.aliyun.com"), ("腾讯云", "tencentcloud", "cloud.tencent.com"),
            ("GitLab", "gitlab", "gitlab.com"), ("GitHub", "github", "github.com"),
            ("Gitee", "gitee", "gitee.com"), ("Docker", "docker", "www.docker.com"),
            ("Kubernetes", "kubernetes", "kubernetes.io"), ("Jenkins", "jenkins", "www.jenkins.io"),
            ("飞书", "feishu", "www.feishu.cn")
        };
        var models = new (string Name, string Key)[]
        {
            ("ChatGPT", "chatgpt"), ("Claude", "claude"), ("Gemini", "gemini"), ("Grok", "grok"),
            ("Copilot", "copilot"), ("Perplexity", "perplexity"), ("Llama", "llama"), ("Mistral", "mistral"),
            ("DeepSeek", "deepseek"), ("通义千问", "qwen"), ("豆包", "doubao"), ("Kimi", "kimi"),
            ("腾讯元宝", "yuanbao"), ("文心一言", "wenxin"), ("智谱 GLM", "zhipu"), ("MiniMax", "minimax")
        };
        const string platforms = "常用平台", ai = "AI 大模型", general = "通用图标";
        Board tools, assistants;
        using (var seed = new LocalStore(directory))
        {
            seed.Register("小林", "TestOnly-123", true);
            tools = seed.AddBoard("研发工具");
            assistants = seed.AddBoard("AI 助手");
            seed.LastBoardId = tools.Id;
            seed.SetWallpaper(new Wallpaper("mist"));
        }
        Show(directory);
        static bool Selected(string name) => Find<Button>(name) is { } b &&
            AutomationProperties.GetItemStatus(b) == "已选择";
        static void CheckGroup(string current)
        {
            foreach (var (group, sample) in new[] { (platforms, "飞书"), (ai, "ChatGPT"), (general, "代码") })
            {
                Check(Selected(group) == (current == group));
                Check((Find<Button>(sample + "图标") != null) == (current == group));
            }
        }

        // At tab size, every new logo must render distinctly from the fallback and its peers.
        static string TabPixels(string key)
        {
            var tile = Art.Tile(key, 22);
            tile.Measure(new Size(22, 22));
            tile.Arrange(new Rect(0, 0, 22, 22));
            var bitmap = new RenderTargetBitmap(22, 22, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(tile);
            var pixels = new byte[22 * 22 * 4];
            bitmap.CopyPixels(pixels, 22 * 4, 0);
            return Convert.ToBase64String(pixels);
        }
        var rendered = new HashSet<string> { TabPixels("globe"), Convert.ToBase64String(new byte[22 * 22 * 4]) };
        void AddIcon(Board board, string group, string name, string key, string host)
        {
            Check(rendered.Add(TabPixels(key)));
            Click("新增应用");
            CheckGroup(platforms);
            Set("应用名称", name);
            Set("应用链接", "https://" + host);
            if (group != platforms) { Click(group); CheckGroup(group); }
            Click(name + "图标");
            Check(Selected(name + "图标"));
            Click("添加应用");
            Check(store.GetApps(board.Id).Single(a => a.Name == name).Icon == key);
        }

        foreach (var brand in brands) AddIcon(tools, platforms, brand.Name, brand.Key, brand.Host);
        Click("编辑 GitLab");
        CheckGroup(platforms);
        Check(Selected("GitLab图标"));
        Snap("brands-picker");
        Click(general); CheckGroup(general);
        Click("代码图标");
        Check(Selected("代码图标"));
        Click(platforms);
        Check(!Selected("GitLab图标"));
        Click("保存修改");
        Click("编辑 GitLab");
        CheckGroup(general);
        Check(Selected("代码图标"));
        Click(platforms);
        Click("GitLab图标"); Click("保存修改");

        Click(assistants.Name);
        foreach (var model in models) AddIcon(assistants, ai, model.Name, model.Key, model.Key + ".example.com");
        Click("编辑 DeepSeek");
        CheckGroup(ai);
        Check(Selected("DeepSeek图标"));
        Snap("models-picker");
        // Browsing another group must preserve the selection, even when saving from that group.
        Click(platforms); CheckGroup(platforms);
        Click(general); CheckGroup(general);
        Click(ai); Check(Selected("DeepSeek图标"));
        Click(platforms); Click("保存修改");
        Check(store.GetApps(assistants.Id).Single(a => a.Name == "DeepSeek").Icon == "deepseek");

        win.Close(); Flush();
        Show(directory);
        var platformsExpected = brands.Select(b => (b.Name, b.Key)).ToArray();
        static void VerifyBoard(Board board, (string Name, string Key)[] expected)
        {
            Check(store.GetApps(board.Id).Select(a => (a.Name, a.Icon)).SequenceEqual(expected));
            Check(expected.All(item => Find<Button>("打开 " + item.Name) != null));
        }
        Click("紧凑图标");
        VerifyBoard(assistants, models);
        Snap("models-home");
        Click("编辑 DeepSeek"); CheckGroup(ai); Check(Selected("DeepSeek图标")); Click("取消");
        Click(tools.Name);
        VerifyBoard(tools, platformsExpected);
        Snap("brands-home");
        Click("编辑 飞书"); CheckGroup(platforms); Check(Selected("飞书图标")); Click("取消");

        var file = Path.Combine(directory, "brands.shiye");
        store.ExportBoards(file, [tools.Id, assistants.Id]);
        var data = store.ReadTransfer(file);
        var imported = store.ImportBoards(data, includeShortcuts: false).Boards;
        Check(data.Boards.Count == 2 && imported.Count == 2);
        for (int i = 0; i < data.Boards.Count; i++)
        {
            var expected = data.Boards[i].Name == tools.Name ? platformsExpected : models;
            Check(data.Boards[i].Apps.Select(a => (a.Name, a.Icon)).SequenceEqual(expected));
            Check(store.GetApps(imported[i].Id).Select(a => (a.Name, a.Icon)).SequenceEqual(expected));
        }
    }
}
