using System.Reflection;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ClubN1MM.Client.Tests;

/// <summary>
/// 自托管测试执行器（与 <c>tests/Server.Tests/TestRunner.cs</c> 同构）。
///
/// 被测代码仍用 MSTest 的 <c>[TestClass]</c>/<c>[TestMethod]</c>/<c>Assert</c> 写（换回标准 vstest
/// 适配器即可零改动复用），这里只负责发现并执行它们：本机 vstest 的 testhost 启动即崩
/// （<c>Win32Exception 5</c>，见 .scratch/issues/I1-test-host-recursion.md），且**禁止**再从
/// 测试链路里调用 dotnet/msbuild/vstest —— 那会把 MSBuild 节点池拖成死等。
/// 退出码非 0 即测试失败。
/// </summary>
public static class TestProgram
{
    public static async Task<int> Main()
    {
        var testTypes = typeof(TestProgram).Assembly
            .GetTypes()
            .Where(t => t.GetCustomAttribute<TestClassAttribute>() is not null)
            .OrderBy(t => t.FullName, StringComparer.Ordinal)
            .ToList();

        var passed = 0;
        var failures = new List<string>();

        Console.WriteLine($"发现 {testTypes.Count} 个测试类");

        foreach (var type in testTypes)
        {
            var methods = type.GetMethods(BindingFlags.Public | BindingFlags.Instance)
                .Where(m => m.GetCustomAttribute<TestMethodAttribute>() is not null)
                .OrderBy(m => m.Name, StringComparer.Ordinal)
                .ToList();

            foreach (var method in methods)
            {
                var displayName = $"{type.Name}.{method.Name}";
                object? instance = null;

                try
                {
                    instance = Activator.CreateInstance(type)
                               ?? throw new InvalidOperationException($"{type.Name} 无法构造（缺少公共无参构造）");
                    InvokeAll(instance, type, typeof(TestInitializeAttribute));
                    await InvokeAsync(instance, method);
                    passed++;
                    Console.WriteLine($"  PASS  {displayName}");
                }
                catch (Exception ex)
                {
                    var actual = Unwrap(ex);
                    failures.Add($"{displayName}{Environment.NewLine}    {actual}");
                    Console.WriteLine($"  FAIL  {displayName}");
                    Console.WriteLine($"        {actual}");
                }
                finally
                {
                    if (instance is not null)
                    {
                        try
                        {
                            await InvokeAllAsync(instance, type, typeof(TestCleanupAttribute));
                        }
                        catch
                        {
                            // 清理失败不掩盖测试结论
                        }

                        if (instance is IAsyncDisposable asyncDisposable)
                        {
                            await asyncDisposable.DisposeAsync();
                        }
                        else if (instance is IDisposable disposable)
                        {
                            disposable.Dispose();
                        }
                    }
                }
            }
        }

        Console.WriteLine();
        Console.WriteLine($"合计：通过 {passed}，失败 {failures.Count}");
        if (failures.Count > 0)
        {
            Console.WriteLine("失败明细：");
            foreach (var failure in failures)
            {
                Console.WriteLine("  " + failure);
            }

            return 1;
        }

        return 0;
    }

    private static Exception Unwrap(Exception ex)
    {
        while (ex is TargetInvocationException { InnerException: not null } tie)
        {
            ex = tie.InnerException!;
        }

        return ex;
    }

    private static void InvokeAll(object instance, Type type, Type attributeType)
    {
        foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Instance)
                     .Where(m => m.GetCustomAttribute(attributeType) is not null))
        {
            method.Invoke(instance, null);
        }
    }

    private static async Task InvokeAllAsync(object instance, Type type, Type attributeType)
    {
        foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Instance)
                     .Where(m => m.GetCustomAttribute(attributeType) is not null))
        {
            if (method.Invoke(instance, null) is Task task)
            {
                await task;
            }
        }
    }

    private static async Task InvokeAsync(object instance, MethodInfo method)
    {
        if (method.Invoke(instance, null) is Task task)
        {
            await task;
        }
    }
}
