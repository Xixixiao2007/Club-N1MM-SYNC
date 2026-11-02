using System.Net;

namespace ClubN1MM.Client.Api;

/// <summary>
/// 与服务端交互的非 2xx / 传输/解析失败。
///
/// 刻意**不**把错误吞成"空状态"：把 401 当成"还没钉版本"或把坏 JSON 当成"没有包"，
/// 会让客户端在赛前安静地不更新（最坏的失效方式）。所有失败都带状态码与正文往外抛。
/// </summary>
public sealed class ApiException : Exception
{
    public ApiException(HttpStatusCode statusCode, string responseBody, string message, Exception? innerException = null)
        : base(message, innerException)
    {
        StatusCode = statusCode;
        ResponseBody = responseBody;
    }

    public HttpStatusCode StatusCode { get; }

    /// <summary>服务端错误正文（排障用；可能为空）。</summary>
    public string ResponseBody { get; }
}
