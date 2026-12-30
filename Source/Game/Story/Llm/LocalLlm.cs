using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using FlaxEngine;
using Debug = FlaxEngine.Debug;

namespace Game;

/// <summary>
/// 本地小模型 (llama.cpp 的 llama-server)。模型和程序放在项目的 LLM 文件夹里 (LLM/setup.ps1 会下载)：
///   LLM/bin/.../llama-server.exe   LLM/model.gguf
/// 第一次用的时候在后台启动，之后一直开着 (编辑器里停止 Play 也不关，下次就不用再等加载)。
/// 关游戏 / 关编辑器时关掉。所有函数都可以在后台线程调用。
/// </summary>
public static class LocalLlm
{
    public const int Port = 8089;
    private static string BaseUrl => $"http://127.0.0.1:{Port}";

    public static string Folder => Path.Combine(Globals.ProjectFolder, "LLM");
    public static string ModelPath => Path.Combine(Folder, "model.gguf");
    private static string PidPath => Path.Combine(Folder, "server.pid");
    private static string LogPath => Path.Combine(Folder, "server.log");

    private static readonly HttpClient Http = new HttpClient { Timeout = TimeSpan.FromMinutes(3) };
    private static readonly object Lock = new object();
    private static Task<bool> _starting;
    private static bool _exitHooked;

    /// <summary>llama-server.exe 的位置，没有就是 null。</summary>
    public static string ServerExe
    {
        get
        {
            var bin = Path.Combine(Folder, "bin");
            if (!Directory.Exists(bin))
                return null;
            return Directory.GetFiles(bin, "llama-server.exe", SearchOption.AllDirectories).FirstOrDefault();
        }
    }

    /// <summary>程序和模型都下载好了。</summary>
    public static bool IsInstalled => ServerExe != null && File.Exists(ModelPath);

    /// <summary>确保模型在运行。第一次要加载模型，大约 5~30 秒。</summary>
    public static Task<bool> EnsureStartedAsync()
    {
        lock (Lock)
        {
            if (_starting == null || (_starting.IsCompleted && !_starting.Result))
                _starting = StartAsync();
            return _starting;
        }
    }

    private static async Task<bool> StartAsync()
    {
        // 已经在跑 (上次 Play 留下的，或者脚本热重载以后)：直接用
        if (await IsHealthyAsync())
            return true;

        var exe = ServerExe;
        if (exe == null || !File.Exists(ModelPath))
        {
            Debug.LogWarning("LocalLlm: 没有找到模型。先运行 LLM/setup.ps1 下载 (llama-server.exe + model.gguf)");
            return false;
        }

        HookExit();
        KillOldServer();

        // -c 上下文长度 (设定 + 比赛记录 + 输出，4096 足够)；--jinja 用模型自带的对话模板 (Qwen3 关思考要用)
        var info = new ProcessStartInfo(exe, $"-m \"{ModelPath}\" --host 127.0.0.1 --port {Port} -c 4096 --jinja --log-file \"{LogPath}\"")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = Path.GetDirectoryName(exe),
        };

        Process process;
        try
        {
            process = Process.Start(info);
        }
        catch (Exception e)
        {
            Debug.LogWarning("LocalLlm: 启动 llama-server 失败: " + e.Message);
            return false;
        }
        if (process == null)
            return false;
        try
        {
            File.WriteAllText(PidPath, process.Id.ToString());
        }
        catch
        {
            // 只是用来关掉旧的进程，写不了也没关系
        }

        Debug.Log("LocalLlm: 正在加载模型...");
        var watch = Stopwatch.StartNew();
        while (watch.Elapsed.TotalSeconds < 90)
        {
            await Task.Delay(500);
            if (process.HasExited)
            {
                Debug.LogWarning($"LocalLlm: llama-server 退出了 (代码 {process.ExitCode})，看 {LogPath}");
                return false;
            }
            if (await IsHealthyAsync())
            {
                Debug.Log($"LocalLlm: 模型准备好了 ({watch.Elapsed.TotalSeconds:0.0} 秒)");
                return true;
            }
        }
        Debug.LogWarning($"LocalLlm: 90 秒了模型还没加载好，看 {LogPath}");
        return false;
    }

    private static async Task<bool> IsHealthyAsync()
    {
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            using var response = await Http.GetAsync(BaseUrl + "/health", cts.Token);
            return response.IsSuccessStatusCode; // 还在加载时是 503
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// 问模型一次。schema 不是 null 时，输出一定是符合这个 JSON Schema 的 JSON (llama.cpp 用语法限制每个字)。
    /// 返回模型写的文字；失败时抛异常。
    /// </summary>
    public static async Task<string> ChatAsync(string system, string user, JsonObject schema, float temperature = 0.8f, int maxTokens = 700)
    {
        if (!await EnsureStartedAsync())
            throw new InvalidOperationException("模型没有启动");

        var body = new JsonObject
        {
            ["messages"] = new JsonArray
            {
                new JsonObject { ["role"] = "system", ["content"] = system },
                new JsonObject { ["role"] = "user", ["content"] = user },
            },
            ["temperature"] = temperature,
            ["max_tokens"] = maxTokens,
            // Qwen3 默认会先“思考”一大段，关掉：快很多，而且 JSON 限制下也没地方写思考
            ["chat_template_kwargs"] = new JsonObject { ["enable_thinking"] = false },
        };
        if (schema != null)
        {
            body["response_format"] = new JsonObject
            {
                ["type"] = "json_schema",
                ["json_schema"] = new JsonObject { ["name"] = "scene", ["schema"] = schema },
            };
        }

        using var content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
        using var response = await Http.PostAsync(BaseUrl + "/v1/chat/completions", content);
        var text = await response.Content.ReadAsStringAsync();
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException($"llama-server 返回 {(int)response.StatusCode}: {text}");

        var reply = JsonNode.Parse(text)?["choices"]?[0]?["message"]?["content"]?.GetValue<string>();
        if (string.IsNullOrWhiteSpace(reply))
            throw new InvalidOperationException("模型没有回答: " + text);
        return reply;
    }

    /// <summary>关掉模型 (释放 1~2 GB 内存)。下次用的时候会自动重新启动。</summary>
    public static void Stop()
    {
        KillOldServer();
        lock (Lock)
            _starting = null;
    }

    private static void HookExit()
    {
        if (_exitHooked)
            return;
        _exitHooked = true;
        Engine.RequestingExit += Stop;
    }

    // 按 server.pid 关掉之前启动的 llama-server (热重载、崩溃以后留下的也能关)
    private static void KillOldServer()
    {
        try
        {
            if (!File.Exists(PidPath))
                return;
            if (int.TryParse(File.ReadAllText(PidPath).Trim(), out int pid))
            {
                try
                {
                    var old = Process.GetProcessById(pid);
                    if (old.ProcessName.StartsWith("llama-server", StringComparison.OrdinalIgnoreCase))
                        old.Kill();
                }
                catch (ArgumentException)
                {
                    // 已经没有这个进程了
                }
            }
            File.Delete(PidPath);
        }
        catch (Exception e)
        {
            Debug.LogWarning("LocalLlm: 关不掉旧的 llama-server: " + e.Message);
        }
    }
}
