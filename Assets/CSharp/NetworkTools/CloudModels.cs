using System;

/// <summary>云端账号。</summary>
[Serializable]
public class AccountDto
{
    public string id;
    public string nickname;
    public string email;
}

[Serializable]
public class LoginResponse
{
    public string token;
    public long expiresAt;
    public AccountDto account;
}

[Serializable]
public class LoginRequestBody
{
    public string account;
    public string secret;
}

[Serializable]
public class UploadRequestBody
{
    public string name;
    public long sizeBytes;
    public string mimeType;
    /// <summary>image / video / audio / file / folder / bundle</summary>
    public string kind;
    /// <summary>原始目录名或相对路径（文件夹包 / 克隆包）</summary>
    public string origin;
}

/// <summary>申请上传凭证后的返回。</summary>
[Serializable]
public class UploadTicketDto
{
    public string remoteId;
    public string uploadUrl;
    public long expiresAt;
}

/// <summary>云端文件元数据。</summary>
[Serializable]
public class RemoteFileDto
{
    public string remoteId;
    public string name;
    public long sizeBytes;
    public long uploadedAt;
    public string kind;
    public string origin;
    public string mimeType;

    /// <summary>文件夹备份 / 克隆包，需要解压还原。</summary>
    public bool IsArchive => kind == "folder" || kind == "bundle";

    public string KindLabel
    {
        get
        {
            switch (kind)
            {
                case "image": return "照片";
                case "video": return "视频";
                case "audio": return "音乐";
                case "folder": return "文件夹包";
                case "bundle": return "克隆包";
                default: return "文件";
            }
        }
    }
}

/// <summary>把顶层 JSON 数组包一层，因为 JsonUtility 不能直接解析裸数组。</summary>
[Serializable]
public class RemoteFileList
{
    public RemoteFileDto[] items;
}

[Serializable]
public class UsageDto
{
    public int fileCount;
    public long usedBytes;
    public long quotaBytes;
}

[Serializable]
public class ErrorDto
{
    public string error;
    public string message;
}
