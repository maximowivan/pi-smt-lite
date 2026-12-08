using System.Diagnostics;
using System.Reflection;

namespace PiSmtLite.Core.Tests;

/// <summary>
/// Minimal fact runner. VSTest/testhost is blocked in this environment (OpenProcess access denied),
/// so the test project is a console app that discovers [Fact]/[Theory] methods directly.
/// </summary>
internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        var filter = args.FirstOrDefault();
        var assembly = typeof(Program).Assembly;
        var passed = 0;
        var failed = 0;
        var skipped = 0;
        var failures = new List<string>();
        var totalStopwatch = Stopwatch.StartNew();

        foreach (var type in assembly.GetTypes().Where(t => t.IsClass && !t.IsAbstract && t.IsPublic).OrderBy(t => t.Name))
        {
            var cases = new List<(MethodInfo Method, object?[]? Arguments, string Name)>();
            foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            {
                if (method.GetCustomAttribute<FactAttribute>() is { } fact)
                {
                    if (filter is not null && !method.Name.Contains(filter, StringComparison.OrdinalIgnoreCase) &&
                        !type.Name.Contains(filter, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    if (fact.Skip is not null)
                    {
                        skipped++;
                        continue;
                    }

                    cases.Add((method, null, $"{type.Name}.{method.Name}"));
                }
                else if (method.GetCustomAttribute<TheoryAttribute>() is { } theory)
                {
                    if (filter is not null && !method.Name.Contains(filter, StringComparison.OrdinalIgnoreCase) &&
                        !type.Name.Contains(filter, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    if (theory.Skip is not null)
                    {
                        skipped++;
                        continue;
                    }

                    var inlineData = method.GetCustomAttributes<InlineDataAttribute>().ToList();
                    if (inlineData.Count == 0)
                    {
                        cases.Add((method, Array.Empty<object?>(), $"{type.Name}.{method.Name}"));
                    }
                    else
                    {
                        foreach (var data in inlineData)
                        {
                            var values = data.GetData(method).FirstOrDefault() ?? Array.Empty<object?>();
                            cases.Add((method, values, $"{type.Name}.{method.Name}({string.Join(", ", values.Select(v => v?.ToString() ?? "null"))})"));
                        }
                    }
                }
            }

            foreach (var testCase in cases)
            {
                var instance = Activator.CreateInstance(type);
                var stopwatch = Stopwatch.StartNew();
                try
                {
                    var result = testCase.Method.Invoke(instance, testCase.Arguments);
                    if (result is Task task)
                    {
                        await task.ConfigureAwait(false);
                    }
                    else if (result is ValueTask valueTask)
                    {
                        await valueTask.ConfigureAwait(false);
                    }

                    passed++;
                    Console.WriteLine($"  PASS  {testCase.Name} ({stopwatch.ElapsedMilliseconds} ms)");
                }
                catch (Exception ex)
                {
                    failed++;
                    var actual = ex is TargetInvocationException { InnerException: not null } tie ? tie.InnerException! : ex;
                    failures.Add($"{testCase.Name}\n    {actual.GetType().Name}: {actual.Message}");
                    Console.WriteLine($"  FAIL  {testCase.Name} ({stopwatch.ElapsedMilliseconds} ms)");
                }
                finally
                {
                    if (instance is IAsyncDisposable asyncDisposable)
                    {
                        await asyncDisposable.DisposeAsync().ConfigureAwait(false);
                    }
                    else if (instance is IDisposable disposable)
                    {
                        disposable.Dispose();
                    }
                }
            }
        }

        totalStopwatch.Stop();
        Console.WriteLine();
        Console.WriteLine($"Итого: {passed} passed, {failed} failed, {skipped} skipped за {totalStopwatch.Elapsed.TotalSeconds:0.00} с");
        if (failures.Count > 0)
        {
            Console.WriteLine();
            foreach (var failure in failures)
            {
                Console.WriteLine("FAILED " + failure);
            }
        }

        return failed == 0 ? 0 : 1;
    }
}
