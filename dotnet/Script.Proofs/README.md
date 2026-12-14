Build with `dotnet build -c Release` here, then run
`dotnet prove bin/Release/net10.0/Script.Proofs.dll --widths 32,64`.
The specs link the VM's bounds helpers and compare them with wider arithmetic
for all signed 32-bit inputs. They cover these helpers only.

The six properties cover single and header-plus-payload reservations, array
indices, execution slices, local-frame placement and call-stack indices.
Frame placement checks that the complete next row fits and that subtracting
the row size restores the caller's base. The call check covers every signed
depth, limit and capacity. The verifier, compiler and VM as a whole are
outside these arithmetic proofs.
