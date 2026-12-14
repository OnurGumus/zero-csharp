Build with `dotnet build -c Release` here, then run
`dotnet prove bin/Release/net10.0/Script.Proofs.dll --widths 32,64`.
The specs link the VM's bounds helpers and compare their arithmetic with wider
calculations over signed 32-bit inputs and their permissions over unsigned
32-bit masks. They cover these helpers only.

The eight properties cover single and header-plus-payload reservations, array
indices, execution slices, local-frame placement, call-stack indices,
permission masks and host-call payments.
Frame placement checks that the complete next row fits and that subtracting
the row size restores the caller's base. The call check covers every signed
depth, limit and capacity. The permission check equates approval with the
absence of missing bits. The payment check bounds the charge by the fuel,
step size and outstanding cost and checks when the balance reaches zero.
The verifier, compiler and VM as a whole are outside these proofs.
