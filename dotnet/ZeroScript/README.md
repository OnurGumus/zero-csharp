# ZeroScript

Let people change a price, choose a label or adjust a sensor threshold
without rebuilding the application. The host selects the data and
operations a rule can use. It can pause the rule, resume it later and
stop it when its execution budget runs out.

[Standalone guide](https://onurgumus.github.io/zero-csharp/guides/zeroscript/command-line.html) ·
[Language reference](https://onurgumus.github.io/zero-csharp/guides/zeroscript/language.html) ·
[VS Code](https://onurgumus.github.io/zero-csharp/guides/zeroscript/vscode.html)

[Try the browser playground](https://onurgumus.github.io/zero-csharp/guides/zeroscript/run-zeroscript.html)
or add the library to a .NET 8, 10 or 11 project.

```sh
dotnet add package ZeroScript --version 0.1.0-preview.9
```

To use the command line tool without a project:

```sh
dotnet tool install --global ZeroScript.Cli --version 0.1.0-preview.9
zeroscript eval 'return input * 2;' --input 21
```

The standalone library has no package dependencies. For a Zero C# application
that also targets zero03, choose `ZeroCSharp.Script` instead. Both libraries
compile the same interpreter. Reference only one in each application.

```csharp
using ZeroScript;

var vm = new ScriptEngine();
if (vm.Compile("return input * 2;") == ScriptStatus.Ready)
{
    if (vm.Start(input: 21, fuel: 100, heapWords: 0, stackSlots: 2)
        == ScriptStatus.Running && vm.Run() == ScriptStatus.Completed)
        Console.WriteLine(vm.Value);  // 42
}
```

Use one engine per active execution. Construction allocates all buffers. Reuse
the engine in zero mode or construct it within a suitable object scope.
Compilation replaces the previous program, even on failure. `ErrorOffset` is
a zero-based UTF-16 position for compile errors. `Start` starts over, while
`Step(n)` resumes for up to n units of the original fuel budget. A nonpositive
step does nothing. After `Completed`, read `TextValue` if `HasTextValue` is
true and `Value` otherwise.

For execution budgets, host callbacks, permissions and isolation, see
the [embedding guide](https://github.com/OnurGumus/zero-csharp/blob/master/libs/Script/README.md).
For untrusted sources, isolate compilation and execution together.
