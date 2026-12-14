Build with `dotnet build -c Release` here, then run
`dotnet prove bin/Release/net10.0/Script.Proofs.dll --widths 32,64`.
The specs link the VM's bounds helpers and compare them with wider arithmetic
for all signed 32-bit inputs. They cover these helpers only.
