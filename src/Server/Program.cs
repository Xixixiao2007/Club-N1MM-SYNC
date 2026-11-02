using ClubN1MM.Shared;

namespace ClubN1MM.Server;

/// <summary>
/// 服务端进程入口。真正的装配在 <see cref="ServerApp"/>，测试与 <c>dotnet run</c> 共用同一入口。
/// </summary>
public static class Program
{
    public static Task<int> Main(string[] args) => ServerApp.RunAsync(args);
}
