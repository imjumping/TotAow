using System;
using System.Collections;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;

/// <summary>登录验证的最终状态。</summary>
public enum LoginCheckStatus
{
    Success,
    PasswordIncorrect,
    ConnectionFailed,
    InvalidInput,
    ServerError,
    Unknown
}

/// <summary>登录验证结果。不阻塞游戏流程，调用方按需提示即可。</summary>
public class LoginCheckResult
{
    public LoginCheckStatus Status { get; }
    public string Code { get; }
    public string Message { get; }
    public long HttpCode { get; }

    public bool IsSuccess => Status == LoginCheckStatus.Success;

    public LoginCheckResult(LoginCheckStatus status, string code, string message, long httpCode = 0)
    {
        Status = status;
        Code = code ?? "";
        Message = message ?? "";
        HttpCode = httpCode;
    }

    public override string ToString()
    {
        return $"[{Status}] {Code}: {Message} (HTTP {HttpCode})";
    }
}

/// <summary>
/// 网络管理器（跨场景常驻）。
/// 目前提供：向 Rust 服务端 POST /api/connect 验证用户名密码。
/// 兼容旧接口 RequestConnect，但建议新代码用 VerifyLogin。
/// </summary>
public class NetworkManager : MonoBehaviour
{
    public static NetworkManager Instance { get; private set; }

    /// <summary>没写端口时默认连 5000。</summary>
    public const int DefaultPort = 5000;

    /// <summary>单次请求超时（秒）。手机走 Wi-Fi 首次连接偶尔很慢，6 秒容易误报超时。</summary>
    public const int RequestTimeoutSeconds = 10;

    /// <summary>连接失败后重试的等待时间（半秒），只重试一次。</summary>
    private const float RetryDelaySeconds = 0.5f;

    private const string ConnectPath = "/api/connect";

    /// <summary>最近一次验证结果，方便其它界面读取。</summary>
    public LoginCheckResult LastLoginResult { get; private set; }

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Debug.Log("Loading里的NetworkManager已经存在，销毁备用的NetworkManager(存在于Main/LoginUI场景。)");
            Destroy(gameObject);
            return;
        }

        Instance = this;
        DontDestroyOnLoad(gameObject); // 跨场景不销毁
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    /// <summary>确保场景里一定有一个 NetworkManager（LoginUI 直接启动时也能用）。</summary>
    public static NetworkManager EnsureInstance()
    {
        if (Instance != null) return Instance;

        GameObject go = new GameObject("NetworkManager");
        return go.AddComponent<NetworkManager>();
    }

    /// <summary>
    /// 异步验证登录信息。
    /// 回调一定在主线程执行（协程恢复），并且不会抛异常打断调用方。
    /// </summary>
    public static void VerifyLogin(string ip, string username, string password, Action<LoginCheckResult> onResult)
    {
        NetworkManager manager = EnsureInstance();
        manager.StartCoroutine(manager.VerifyRoutine(ip, username, password, onResult));
    }

    /// <summary>
    /// 兼容旧代码：连接成功调 onSuccess，否则调 onFailed(错误信息)。
    /// 新代码建议直接用 VerifyLogin，能区分“密码错误”和“连不上”。
    /// </summary>
    public void RequestConnect(string ip, string username, string password,
        Action onSuccess, Action<string> onFailed)
    {
        VerifyLogin(ip, username, password, result =>
        {
            if (result.IsSuccess) onSuccess?.Invoke();
            else onFailed?.Invoke(result.Message);
        });
    }

    private IEnumerator VerifyRoutine(string ip, string username, string password,
        Action<LoginCheckResult> onResult)
    {
        string address = NormalizeAddress(ip);

        // 桌面端留空时沿用 127.0.0.1；Android 上留空没有意义（那是手机自己），直接拦下来。
        if (address.Length == 0 && !IsAndroidRuntime)
        {
            address = Globaldata.DefaultServerIP;
        }

        LoginCheckResult result;

        // 先把「这个地址在 Android 上根本不可能通」的情况挡掉，
        // 否则用户只会看到一句笼统的「无法连接服务器」，永远查不出是填了 127.0.0.1。
        string addressProblem = DescribeAddressProblem(address);
        if (addressProblem != null)
        {
            result = new LoginCheckResult(LoginCheckStatus.ConnectionFailed, "INVALID_ADDRESS", addressProblem, 0);
            Debug.LogWarning($"<color=orange>[Network] 地址被拒绝: {result}</color>");
            LastLoginResult = result;
            Globaldata.LoggedIn = false;
            SafeInvoke(onResult, result);
            yield break;
        }

        string url = BuildServerUrl(address, ConnectPath);

        AuthRequest payload = new AuthRequest
        {
            ip = address,
            username = (username ?? "").Trim(),
            password = password ?? ""
        };

        byte[] body = Encoding.UTF8.GetBytes(JsonUtility.ToJson(payload));

        // 手机上 Wi-Fi 刚唤醒 / 刚切网时第一次连接常失败，重试一次能省掉一大半「重进一次就好了」。
        int attempts = IsAndroidRuntime ? 2 : 1;
        LoginCheckResult[] slot = new LoginCheckResult[1];

        for (int attempt = 1; attempt <= attempts; attempt++)
        {
            yield return SendVerify(url, body, slot);
            result = slot[0];
            if (result == null || result.Status != LoginCheckStatus.ConnectionFailed || attempt == attempts)
            {
                break;
            }

            Debug.LogWarning($"[Network] 第 {attempt} 次连接失败，{RetryDelaySeconds}s 后重试: {result.Message}");
            yield return new WaitForSecondsRealtime(RetryDelaySeconds);
        }

        result = slot[0] ?? new LoginCheckResult(LoginCheckStatus.Unknown, "NO_RESULT", "请求没有产生结果");

        LastLoginResult = result;
        Globaldata.LoggedIn = result.IsSuccess;

        if (result.IsSuccess)
            Debug.Log($"<color=green>[Network] 登录验证成功: {result}</color>");
        else
            Debug.LogWarning($"<color=orange>[Network] 登录验证失败: {result}</color>");

        SafeInvoke(onResult, result);
    }

    /// <summary>发一次 /api/connect，把结果塞进 slot（协程里没法 out 参数）。</summary>
    private IEnumerator SendVerify(string url, byte[] body, LoginCheckResult[] slot)
    {
        using (UnityWebRequest req = new UnityWebRequest(url, UnityWebRequest.kHttpVerbPOST))
        {
            req.uploadHandler = new UploadHandlerRaw(body);
            req.downloadHandler = new DownloadHandlerBuffer();
            req.SetRequestHeader("Content-Type", "application/json");
            req.SetRequestHeader("Accept", "application/json");
            req.timeout = RequestTimeoutSeconds;

            Debug.Log($"<color=yellow>[Network] 验证登录: {url}</color>");

            yield return req.SendWebRequest();

            slot[0] = Interpret(req);

            if (slot[0].IsSuccess)
            {
                AuthResponse parsed = TryParse(req.downloadHandler != null ? req.downloadHandler.text : null);
                if (parsed != null && !string.IsNullOrEmpty(parsed.token))
                {
                    CloudApi.SetToken(parsed.token);
                }
            }
            else if (slot[0].Status == LoginCheckStatus.ConnectionFailed)
            {
                // 原始错误（DNS 失败 / 连接被拒 / 超时）比笼统的提示有用得多，必须留在日志里
                Debug.LogWarning($"[Network] 连接失败详情: result={req.result} code={req.responseCode} error={req.error}");
            }
        }
    }

    private static void SafeInvoke(Action<LoginCheckResult> onResult, LoginCheckResult result)
    {
        try
        {
            onResult?.Invoke(result);
        }
        catch (Exception e)
        {
            Debug.LogException(e);
        }
    }

    /// <summary>
    /// 编辑器里跑 Android 逻辑（真机调试）时也要按 Android 处理，所以只看编译目标。
    /// </summary>
    public static bool IsAndroidRuntime
    {
        get
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            return true;
#else
            return false;
#endif
        }
    }

    /// <summary>
    /// 清洗用户输入的服务器地址：
    /// 去掉全角冒号/斜杠（中文输入法常见）、空格、引号，以及结尾多余的 /。
    /// </summary>
    public static string NormalizeAddress(string raw)
    {
        if (raw == null) return string.Empty;

        string value = raw.Trim();

        // MediaPlayer 里复制来的地址经常带引号、全角符号
        value = value
            .Replace('：', ':')
            .Replace('／', '/')
            .Replace('。', '.')
            .Replace("“", string.Empty)
            .Replace("”", string.Empty)
            .Replace("\"", string.Empty)
            .Replace("'", string.Empty)
            .Replace(" ", string.Empty)
            .Replace("\t", string.Empty);

        while (value.EndsWith("/", StringComparison.Ordinal))
        {
            value = value.Substring(0, value.Length - 1);
        }

        return value;
    }

    /// <summary>127.0.0.1 / localhost / 0.0.0.0 这类「只能连到自己」的地址。</summary>
    public static bool IsLoopback(string raw)
    {
        string value = NormalizeAddress(raw);
        if (value.Length == 0) return false;

        string host = value;

        if (value.Contains("://"))
        {
            if (!Uri.TryCreate(value, UriKind.Absolute, out Uri uri) || string.IsNullOrEmpty(uri.Host))
            {
                return false;
            }

            host = uri.Host;
        }
        else if (value.StartsWith("[", StringComparison.Ordinal))
        {
            int close = value.IndexOf(']');
            host = close > 0 ? value.Substring(1, close - 1) : value;
        }
        else
        {
            int firstColon = value.IndexOf(':');
            bool looksLikeIpv6 = firstColon >= 0 && value.IndexOf(':', firstColon + 1) >= 0;
            if (!looksLikeIpv6 && firstColon > 0)
            {
                host = value.Substring(0, firstColon);
            }
        }

        host = host.Trim('[', ']').ToLowerInvariant();

        return host == "localhost"
            || host == "::1"
            || host == "0.0.0.0"
            || host == "127.0.0.1"
            || host.StartsWith("127.", StringComparison.Ordinal);
    }

    /// <summary>
    /// 返回「这个地址为什么连不上」的说明；返回 null 表示地址可用。
    /// 桌面端允许留空（会退回 127.0.0.1），Android 上必须填电脑的局域网 IP。
    /// </summary>
    public static string DescribeAddressProblem(string raw)
    {
        string address = NormalizeAddress(raw);

        if (address.Length == 0)
        {
            return IsAndroidRuntime
                ? "没有填服务器地址。Android 上要填电脑的局域网 IP，例如 192.168.3.162:5000（手机和电脑连同一个 Wi-Fi）"
                : null;
        }

        string withScheme = address.Contains("://") ? address : "http://" + address;

        if (!Uri.TryCreate(withScheme, UriKind.Absolute, out Uri uri) || string.IsNullOrEmpty(uri.Host))
        {
            return $"服务器地址格式不对：{raw}。正确写法像 192.168.3.162:5000 或 http://192.168.3.162:5000";
        }

        if (IsAndroidRuntime && IsLoopback(address))
        {
            return $"Android 上 {address} 指的是手机自己，连不到电脑。请填电脑的局域网 IP，例如 192.168.3.162:5000，并确认手机和电脑在同一个 Wi-Fi";
        }

        return null;
    }

    /// <summary>
    /// 把服务器地址规范化成 http(s)://host:port/path。
    /// 支持：
    ///   127.0.0.1
    ///   127.0.0.1:5000
    ///   http://127.0.0.1:5000
    ///   https://example.com:443
    /// </summary>
    public static string BuildServerUrl(string rawAddress, string apiPath)
    {
        string address = NormalizeAddress(rawAddress);

        if (address.Length == 0)
        {
            // Android 上没有「默认服务器」这回事，硬塞 127.0.0.1 只会让人以为网络坏了
            address = IsAndroidRuntime ? "127.0.0.1" : Globaldata.DefaultServerIP;
        }

        bool hasExplicitScheme = address.Contains("://");
        if (!hasExplicitScheme)
            address = "http://" + address;

        if (!Uri.TryCreate(address, UriKind.Absolute, out Uri uri) || string.IsNullOrEmpty(uri.Host))
        {
            Debug.LogWarning($"[Network] 服务器地址 '{rawAddress}' 无效，回退到 {Globaldata.DefaultServerIP}:{DefaultPort}");
            uri = new Uri($"http://{Globaldata.DefaultServerIP}:{DefaultPort}");
            hasExplicitScheme = false;
        }

        // 没写端口时：
        // - 只填 IP/域名 -> 用 TotAow 服务端默认端口 5000
        // - 明确写了 http:// 或 https:// -> 尊重协议默认端口（80/443）
        int port = HasExplicitPort(uri)
            ? uri.Port
            : (hasExplicitScheme ? uri.Port : DefaultPort);

        UriBuilder builder = new UriBuilder(uri.Scheme, uri.Host, port)
        {
            Path = string.IsNullOrEmpty(apiPath) ? "/" : apiPath,
            Query = string.Empty,
            Fragment = string.Empty
        };

        return builder.Uri.ToString();
    }

    /// <summary>判断 URI 里是否写了端口（Uri.Port 对默认端口会返回 80/443，不能直接用来判断）。</summary>
    private static bool HasExplicitPort(Uri uri)
    {
        string authority = uri.Authority;

        // IPv6: [::1]:5000
        if (authority.StartsWith("["))
        {
            int close = authority.IndexOf(']');
            return close >= 0 && authority.Length > close + 1 && authority[close + 1] == ':';
        }

        return authority.Contains(":");
    }

    private static LoginCheckResult Interpret(UnityWebRequest req)
    {
        long httpCode = req.responseCode;
        string text = req.downloadHandler != null ? req.downloadHandler.text : null;
        AuthResponse body = TryParse(text);

        // 传输层失败（DNS、拒绝连接、超时、断网）
        if (httpCode == 0 || req.result == UnityWebRequest.Result.ConnectionError)
        {
            string detail = string.IsNullOrEmpty(req.error) ? "无法连接服务器" : req.error;
            string target = DescribeTarget(req.url);

            // 手机上失败原因基本就三类：IP 不通、端口没开、两台设备不在同一个网段。
            // 直接把目标地址和排查顺序写进提示，比一句「无法连接服务器」有用得多。
            string hint = IsAndroidRuntime
                ? "检查：手机和电脑是否在同一个 Wi-Fi、电脑防火墙是否放行该端口、服务端是否监听 0.0.0.0"
                : "检查服务端是否在运行、端口是否被防火墙挡住";

            return new LoginCheckResult(
                LoginCheckStatus.ConnectionFailed,
                "NETWORK_UNREACHABLE",
                $"连不上 {target}（{detail}）。{hint}",
                httpCode);
        }

        if (req.result == UnityWebRequest.Result.DataProcessingError)
        {
            return new LoginCheckResult(
                LoginCheckStatus.ServerError,
                "DATA_PROCESSING_ERROR",
                "服务端返回的数据无法解析",
                httpCode);
        }

        if (body != null)
        {
            string code = body.code ?? "";

            if (httpCode == 200 && (body.ok || body.success))
            {
                return new LoginCheckResult(
                    LoginCheckStatus.Success,
                    string.IsNullOrEmpty(code) ? "OK" : code,
                    string.IsNullOrEmpty(body.message) ? "连接成功" : body.message,
                    httpCode);
            }

            if (IsPasswordErrorCode(code) || httpCode == 401 || httpCode == 403)
            {
                return new LoginCheckResult(
                    LoginCheckStatus.PasswordIncorrect,
                    string.IsNullOrEmpty(code) ? "INVALID_PASSWORD" : code,
                    string.IsNullOrEmpty(body.message) ? "密码错误" : body.message,
                    httpCode);
            }

            if (code == "MISSING_CREDENTIALS" || httpCode == 400)
            {
                return new LoginCheckResult(
                    LoginCheckStatus.InvalidInput,
                    string.IsNullOrEmpty(code) ? "MISSING_CREDENTIALS" : code,
                    string.IsNullOrEmpty(body.message) ? "请输入用户名和密码" : body.message,
                    httpCode);
            }

            if (httpCode >= 500)
            {
                return new LoginCheckResult(
                    LoginCheckStatus.ServerError,
                    string.IsNullOrEmpty(code) ? "SERVER_ERROR" : code,
                    string.IsNullOrEmpty(body.message) ? "服务器内部错误" : body.message,
                    httpCode);
            }

            return new LoginCheckResult(
                LoginCheckStatus.ServerError,
                string.IsNullOrEmpty(code) ? $"HTTP_{httpCode}" : code,
                string.IsNullOrEmpty(body.message) ? $"服务端返回异常 (HTTP {httpCode})" : body.message,
                httpCode);
        }

        // 兼容旧服务端：只要 HTTP 200 但没返回 JSON，就认为连通。
        // 我们自己配套的 Rust 服务端始终返回 JSON，因此不会走到这里。
        if (httpCode == 200)
        {
            return new LoginCheckResult(LoginCheckStatus.Success, "OK", "连接成功", httpCode);
        }

        if (httpCode == 401 || httpCode == 403)
        {
            return new LoginCheckResult(LoginCheckStatus.PasswordIncorrect, "INVALID_PASSWORD", "密码错误", httpCode);
        }

        if (httpCode == 400 || httpCode == 422)
        {
            return new LoginCheckResult(LoginCheckStatus.InvalidInput, "INVALID_REQUEST", "登录信息格式不正确", httpCode);
        }

        if (httpCode >= 500)
        {
            return new LoginCheckResult(LoginCheckStatus.ServerError, $"HTTP_{httpCode}", "服务器内部错误", httpCode);
        }

        if (httpCode == 404)
        {
            return new LoginCheckResult(LoginCheckStatus.ServerError, "NOT_FOUND", "服务端接口不存在 (404)", httpCode);
        }

        if (req.result != UnityWebRequest.Result.Success)
        {
            return new LoginCheckResult(
                LoginCheckStatus.ConnectionFailed,
                "REQUEST_FAILED",
                string.IsNullOrEmpty(req.error) ? "网络请求失败" : req.error,
                httpCode);
        }

        return new LoginCheckResult(LoginCheckStatus.Unknown, "UNKNOWN", $"未知响应 (HTTP {httpCode})", httpCode);
    }

    /// <summary>把 url 里的 host:port 提出来，用于提示文案。</summary>
    private static string DescribeTarget(string url)
    {
        if (string.IsNullOrEmpty(url)) return "服务器";

        if (Uri.TryCreate(url, UriKind.Absolute, out Uri uri) && !string.IsNullOrEmpty(uri.Host))
        {
            return $"{uri.Host}:{uri.Port}";
        }

        return url;
    }

    private static bool IsPasswordErrorCode(string code)
    {
        return code == "INVALID_PASSWORD"
            || code == "INVALID_CREDENTIALS"
            || code == "UNAUTHORIZED"
            || code == "USER_NOT_FOUND"
            || code == "WRONG_PASSWORD";
    }

    private static AuthResponse TryParse(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;

        try
        {
            return JsonUtility.FromJson<AuthResponse>(json);
        }
        catch (Exception e)
        {
            Debug.LogWarning("[Network] 服务端返回的不是预期 JSON: " + e.Message);
            return null;
        }
    }

    [Serializable]
    private class AuthRequest
    {
        public string ip;
        public string username;
        public string password;
    }

    [Serializable]
    private class AuthResponse
    {
        // ok 是配套 Rust 服务端的字段；success 兼容其它实现。
        public bool ok;
        public bool success;
        public string code;
        public string message;
        public string username;
        public string token;
        public long timestamp;
    }
}
