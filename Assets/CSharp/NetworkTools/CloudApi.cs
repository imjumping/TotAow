using System;
using System.Collections;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;

/// <summary>一次上传的结果。</summary>
public class UploadOutcome
{
    public bool ok;
    public string message;
    public RemoteFileDto file;

    public static UploadOutcome Success(RemoteFileDto file) => new UploadOutcome { ok = true, file = file };
    public static UploadOutcome Fail(string message) => new UploadOutcome { ok = false, message = message };
}

/// <summary>
/// 云端接口（Unity 版），对接自托管 TotAow 服务端。
///
/// 上传和 native 端一致：先 `POST /api/uploads` 拿凭证，再用 PUT 把文件本体推上去；
/// PUT 用 <see cref="UploadHandlerFile"/> 直接从磁盘流式发送，不会把大文件整个读进内存。
///
/// token 存在 PlayerPrefs 里；登录界面（<see cref="NetworkManager"/>）连上后会顺手把 token 写进来，
/// 备份按钮就不需要再登一次。万一没有 token，上传前会用配置文件里的账号自动登一次。
/// </summary>
public class CloudApi : MonoBehaviour
{
    private const string TokenKey = "totaow.token";
    private const int TimeoutSeconds = 60;
    private const int UploadTimeoutSeconds = 600;

    public static CloudApi Instance { get; private set; }

    /// <summary>接口已经接通真实服务端。</summary>
    public static bool IsImplemented => true;

    public static bool HasToken => !string.IsNullOrEmpty(Token);

    public static string Token => PlayerPrefs.GetString(TokenKey, string.Empty);

    public static void SetToken(string token)
    {
        PlayerPrefs.SetString(TokenKey, token ?? string.Empty);
        PlayerPrefs.Save();
    }

    public static void ClearToken()
    {
        PlayerPrefs.DeleteKey(TokenKey);
        PlayerPrefs.Save();
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        Instance = null;
    }

    private static CloudApi Ensure()
    {
        if (Instance != null) return Instance;

        GameObject go = new GameObject("CloudApi");
        DontDestroyOnLoad(go);
        return go.AddComponent<CloudApi>();
    }

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    // ==================================================================
    // 对外接口
    // ==================================================================

    /// <summary>用账号密码换一个 token。</summary>
    public static void Login(string account, string secret, Action<bool, string> onDone)
    {
        CloudApi runner = Ensure();
        runner.StartCoroutine(runner.LoginRoutine(account, secret, onDone));
    }

    public static void Logout()
    {
        ClearToken();
    }

    /// <summary>上传一个文件（文件夹请先在调用方展开）。</summary>
    public static void Upload(PickedItem item, Action<UploadOutcome> onDone)
    {
        if (item == null)
        {
            onDone?.Invoke(UploadOutcome.Fail("没有选中文件"));
            return;
        }

        UploadArchive(item.path, item.name, KindOf(item.kind), string.Empty, onDone);
    }

    /// <summary>上传任意本地文件；kind 传 folder / bundle 时服务端会按“包”记录。</summary>
    public static void UploadArchive(
        string path,
        string name,
        string kind,
        string origin,
        Action<UploadOutcome> onDone)
    {
        CloudApi runner = Ensure();
        runner.StartCoroutine(runner.UploadRoutine(path, name, kind, origin, onDone));
    }

    /// <summary>下载到指定目录，回调 (保存路径, 错误信息)。</summary>
    public static void Download(RemoteFileDto file, string targetDir, Action<string, string> onDone)
    {
        CloudApi runner = Ensure();
        runner.StartCoroutine(runner.DownloadRoutine(file, targetDir, onDone));
    }

    public static void FetchUsage(Action<UsageDto> onOk, Action<string> onError)
    {
        CloudApi runner = Ensure();
        runner.StartCoroutine(runner.GetRoutine("/api/usage", onOk, onError));
    }

    public static void FetchFiles(Action<RemoteFileDto[]> onOk, Action<string> onError)
    {
        CloudApi runner = Ensure();
        runner.StartCoroutine(runner.FetchFilesRoutine(onOk, onError));
    }

    public static void Delete(string remoteId, Action<bool, string> onDone)
    {
        CloudApi runner = Ensure();
        runner.StartCoroutine(runner.DeleteRoutine(remoteId, onDone));
    }

    /// <summary>没有 token 时，用配置文件里存的账号自动登一次。</summary>
    public static void EnsureToken(Action<bool, string> onDone)
    {
        if (HasToken)
        {
            onDone?.Invoke(true, null);
            return;
        }

        if (string.IsNullOrEmpty(Globaldata.Username) || string.IsNullOrEmpty(Globaldata.Password))
        {
            onDone?.Invoke(false, "还没登录，先在登录页连一次服务器");
            return;
        }

        Login(Globaldata.Username, Globaldata.Password, onDone);
    }

    // ==================================================================
    // 协程实现
    // ==================================================================

    private IEnumerator LoginRoutine(string account, string secret, Action<bool, string> onDone)
    {
        LoginRequestBody body = new LoginRequestBody { account = account, secret = secret };
        using (UnityWebRequest request = BuildJson("/api/auth/login", "POST", JsonUtility.ToJson(body), false))
        {
            yield return request.SendWebRequest();

            if (request.result != UnityWebRequest.Result.Success)
            {
                onDone?.Invoke(false, Describe(request));
                yield break;
            }

            LoginResponse response = null;
            try
            {
                response = JsonUtility.FromJson<LoginResponse>(request.downloadHandler.text);
            }
            catch (Exception error)
            {
                Debug.LogWarning("[Cloud] 登录返回解析失败：" + error.Message);
            }

            if (response == null || string.IsNullOrEmpty(response.token))
            {
                onDone?.Invoke(false, "服务器没有返回 token");
                yield break;
            }

            SetToken(response.token);
            onDone?.Invoke(true, "登录成功");
        }
    }

    private IEnumerator UploadRoutine(
        string path,
        string name,
        string kind,
        string origin,
        Action<UploadOutcome> onDone)
    {
        bool hasToken = false;
        string tokenError = null;
        yield return EnsureTokenRoutine((ok, message) =>
        {
            hasToken = ok;
            tokenError = message;
        });

        if (!hasToken)
        {
            onDone?.Invoke(UploadOutcome.Fail(tokenError ?? "还没登录"));
            yield break;
        }

        long size = 0;
        try
        {
            if (File.Exists(path)) size = new FileInfo(path).Length;
        }
        catch (Exception)
        {
            // 读不到大小就交给服务端按实际收到的字节算
        }

        // 1) 申请凭证
        UploadRequestBody body = new UploadRequestBody
        {
            name = name,
            sizeBytes = size,
            mimeType = BackupPickerService.GuessMime(path, kind),
            kind = kind,
            origin = origin
        };

        string uploadUrl = null;
        using (UnityWebRequest request = BuildJson("/api/uploads", "POST", JsonUtility.ToJson(body), true))
        {
            yield return request.SendWebRequest();

            if (request.result != UnityWebRequest.Result.Success)
            {
                onDone?.Invoke(UploadOutcome.Fail(Describe(request)));
                yield break;
            }

            UploadTicketDto ticket = null;
            try
            {
                ticket = JsonUtility.FromJson<UploadTicketDto>(request.downloadHandler.text);
            }
            catch (Exception error)
            {
                Debug.LogWarning("[Cloud] 凭证解析失败：" + error.Message);
            }

            if (ticket == null || string.IsNullOrEmpty(ticket.uploadUrl))
            {
                onDone?.Invoke(UploadOutcome.Fail("服务器没有返回上传地址"));
                yield break;
            }

            uploadUrl = ticket.uploadUrl;
        }

        // 2) 直接把文件推上去
        using (UnityWebRequest put = new UnityWebRequest(uploadUrl, UnityWebRequest.kHttpVerbPUT))
        {
            put.uploadHandler = new UploadHandlerFile(path);
            put.downloadHandler = new DownloadHandlerBuffer();
            put.timeout = UploadTimeoutSeconds;

            yield return put.SendWebRequest();

            if (put.result != UnityWebRequest.Result.Success)
            {
                onDone?.Invoke(UploadOutcome.Fail(Describe(put)));
                yield break;
            }

            RemoteFileDto file = null;
            try
            {
                file = JsonUtility.FromJson<RemoteFileDto>(put.downloadHandler.text);
            }
            catch (Exception error)
            {
                Debug.LogWarning("[Cloud] 上传返回解析失败：" + error.Message);
            }

            onDone?.Invoke(UploadOutcome.Success(file));
        }
    }

    private IEnumerator EnsureTokenRoutine(Action<bool, string> onDone)
    {
        if (HasToken)
        {
            onDone?.Invoke(true, null);
            yield break;
        }

        if (string.IsNullOrEmpty(Globaldata.Username) || string.IsNullOrEmpty(Globaldata.Password))
        {
            onDone?.Invoke(false, "还没登录，先在登录页连一次服务器");
            yield break;
        }

        bool ok = false;
        string message = null;
        yield return LoginRoutine(Globaldata.Username, Globaldata.Password, (success, info) =>
        {
            ok = success;
            message = info;
        });
        onDone?.Invoke(ok, message);
    }

    private IEnumerator GetRoutine<T>(string path, Action<T> onOk, Action<string> onError)
    {
        using (UnityWebRequest request = BuildJson(path, "GET", null, true))
        {
            yield return request.SendWebRequest();

            if (request.result != UnityWebRequest.Result.Success)
            {
                onError?.Invoke(Describe(request));
                yield break;
            }

            T parsed = default;
            try
            {
                parsed = JsonUtility.FromJson<T>(request.downloadHandler.text);
            }
            catch (Exception error)
            {
                onError?.Invoke("返回解析失败：" + error.Message);
                yield break;
            }
            onOk?.Invoke(parsed);
        }
    }

    private IEnumerator DownloadRoutine(
        RemoteFileDto file,
        string targetDir,
        Action<string, string> onDone)
    {
        if (file == null || string.IsNullOrEmpty(file.remoteId))
        {
            onDone?.Invoke(null, "文件信息不完整");
            yield break;
        }

        bool hasToken = false;
        string tokenError = null;
        yield return EnsureTokenRoutine((ok, message) =>
        {
            hasToken = ok;
            tokenError = message;
        });

        if (!hasToken)
        {
            onDone?.Invoke(null, tokenError ?? "还没登录");
            yield break;
        }

        if (string.IsNullOrEmpty(targetDir))
        {
            onDone?.Invoke(null, "没有目标目录");
            yield break;
        }

        try
        {
            Directory.CreateDirectory(targetDir);
        }
        catch (Exception error)
        {
            onDone?.Invoke(null, "创建目录失败：" + error.Message);
            yield break;
        }

        string path = Path.Combine(targetDir, SanitizeFileName(file.name));
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch (Exception)
        {
            // 删不掉就让 DownloadHandlerFile 覆盖写
        }

        string url = NetworkManager.BuildServerUrl(
            Globaldata.ServerIP,
            "/download/" + UnityWebRequest.EscapeURL(file.remoteId));

        using (UnityWebRequest request = UnityWebRequest.Get(url))
        {
            request.downloadHandler = new DownloadHandlerFile(path);
            request.timeout = UploadTimeoutSeconds;
            if (HasToken) request.SetRequestHeader("Authorization", "Bearer " + Token);

            yield return request.SendWebRequest();

            if (request.result != UnityWebRequest.Result.Success)
            {
                try
                {
                    if (File.Exists(path)) File.Delete(path);
                }
                catch (Exception)
                {
                    // 清理失败不影响错误上报
                }
                onDone?.Invoke(null, Describe(request));
                yield break;
            }
        }

        onDone?.Invoke(path, null);
    }

    private IEnumerator FetchFilesRoutine(Action<RemoteFileDto[]> onOk, Action<string> onError)
    {
        // 服务端 /api/files 需要 token。没有 token 时先用配置文件里的账号自动登一次，
        // 否则只会拿到 401（服务端对 401 不记日志，排查时看起来像"请求没发出"）。
        if (!HasToken)
        {
            bool loggedIn = false;
            string loginError = null;
            yield return EnsureTokenRoutine((ok, message) =>
            {
                loggedIn = ok;
                loginError = message;
            });

            if (!loggedIn)
            {
                onError?.Invoke(loginError ?? "还没登录，先在登录页连一次服务器");
                yield break;
            }
        }

        using (UnityWebRequest request = BuildJson("/api/files", "GET", null, true))
        {
            yield return request.SendWebRequest();

            if (request.result != UnityWebRequest.Result.Success)
            {
                onError?.Invoke(Describe(request));
                yield break;
            }

            try
            {
                // 服务端返回的是裸数组，JsonUtility 需要包一层
                string wrapped = "{\"items\":" + request.downloadHandler.text + "}";
                RemoteFileList list = JsonUtility.FromJson<RemoteFileList>(wrapped);
                onOk?.Invoke(list?.items ?? new RemoteFileDto[0]);
            }
            catch (Exception error)
            {
                onError?.Invoke("返回解析失败：" + error.Message);
            }
        }
    }

    private IEnumerator DeleteRoutine(string remoteId, Action<bool, string> onDone)
    {
        using (UnityWebRequest request = BuildJson("/api/files/" + UnityWebRequest.EscapeURL(remoteId), "DELETE", null, true))
        {
            yield return request.SendWebRequest();

            if (request.result != UnityWebRequest.Result.Success)
            {
                onDone?.Invoke(false, Describe(request));
                yield break;
            }
            onDone?.Invoke(true, null);
        }
    }

    // ==================================================================
    // 工具
    // ==================================================================

    private static string KindOf(BackupPickKind kind)
    {
        switch (kind)
        {
            case BackupPickKind.Photos: return "image";
            case BackupPickKind.Videos: return "video";
            case BackupPickKind.Folder: return "folder";
            default: return "file";
        }
    }

    private static string SanitizeFileName(string raw)
    {
        string name = string.IsNullOrEmpty(raw) ? "totaow-file" : raw;
        char[] invalid = Path.GetInvalidFileNameChars();
        for (int i = 0; i < invalid.Length; i++) name = name.Replace(invalid[i], '_');
        return name.Trim();
    }

    private static UnityWebRequest BuildJson(string path, string method, string json, bool authorized)
    {
        string url = NetworkManager.BuildServerUrl(Globaldata.ServerIP, path);
        UnityWebRequest request = new UnityWebRequest(url, method);

        // 只有带 body 的请求才挂 uploadHandler。
        // GET（拉清单、删除前查询）挂 UploadHandlerRaw 会让 IL2CPP 网络层一直等 body，
        // 连接根本不发出，最终 60 秒超时并报 "Request timeout"（抓包看不到任何 SYN）。
        bool sendsBody = !string.Equals(method, "GET", StringComparison.OrdinalIgnoreCase);
        if (sendsBody)
        {
            byte[] payload = Encoding.UTF8.GetBytes(string.IsNullOrEmpty(json) ? "{}" : json);
            request.uploadHandler = new UploadHandlerRaw(payload);
        }
        else if (!string.IsNullOrEmpty(json))
        {
            // 极少数场景需要 GET 带 body（例如带查询参数的鉴权），这时才挂。
            byte[] payload = Encoding.UTF8.GetBytes(json);
            request.uploadHandler = new UploadHandlerRaw(payload);
        }

        request.downloadHandler = new DownloadHandlerBuffer();
        request.SetRequestHeader("Accept", "application/json");
        if (sendsBody)
        {
            request.SetRequestHeader("Content-Type", "application/json; charset=utf-8");
        }
        request.timeout = TimeoutSeconds;

        if (authorized && HasToken)
        {
            request.SetRequestHeader("Authorization", "Bearer " + Token);
        }

        return request;
    }

    private static string Describe(UnityWebRequest request)
    {
        string text = request.downloadHandler != null ? request.downloadHandler.text : null;
        if (!string.IsNullOrEmpty(text))
        {
            try
            {
                ErrorDto error = JsonUtility.FromJson<ErrorDto>(text);
                if (error != null && !string.IsNullOrEmpty(error.message))
                {
                    return error.message;
                }
            }
            catch (Exception)
            {
                // 不是我们的错误结构，走下面的兜底
            }
        }

        if (request.result == UnityWebRequest.Result.ConnectionError)
        {
            return "连不上服务器：" + (string.IsNullOrEmpty(request.error) ? "网络错误" : request.error);
        }

        return $"服务器返回 HTTP {request.responseCode}";
    }
}
