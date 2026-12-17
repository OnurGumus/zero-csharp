Build with `dotnet build -c Release` here, then run
`dotnet prove bin/Release/net10.0/Script.Proofs.dll --widths 32,64`.
The specs link the VM's bounds helpers and compare their arithmetic with wider
calculations over signed 32-bit inputs and their permissions over unsigned
32-bit masks. They cover these helpers only.

The fourteen properties cover single and header-plus-payload reservations, array
indices, execution slices, local-frame placement, call-stack indices,
permission masks, host-call payments, input charges, string reservation and copy
addresses, and scope exits. The scope checks cover the restored cursor for
borrowed and local rows, rejection of rows crossing a checkpoint, and the
source and destination of each forward copy, including the header.
The string checks cover the combined length, header, shared
heap limit and the destination of every payload write.
Frame placement checks that the complete next row fits and that subtracting
the row size restores the caller's base. The call check covers every signed
depth, limit and capacity. The permission check equates approval with the
absence of missing bits. The payment check bounds the charge by the fuel,
step size and outstanding cost and checks when the balance reaches zero.
The input check verifies that a positive reader or copy cost is fully paid
or rejected without overflow for all signed fuel and cost values.
The host-call slot check covers argument removal, preserving the caller's
operands and making room for one result even for zero-argument calls.
The verifier, compiler, async scheduling and VM as a whole are outside these
proofs.
