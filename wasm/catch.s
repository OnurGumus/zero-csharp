# Catch.Run for wasm32. The C# runtime already stored the exception in
# the innermost CatchFrame. Only this module's private tag returns to
# ZeroCatchCall. Traps and exceptions from the host must still propagate.
    .tabletype __indirect_function_table, funcref
    .globaltype __stack_pointer, i32
    .tagtype zero_catch
zero_catch:

    .section .text.ZeroCatchCall,"",@
    .globl ZeroCatchCall
ZeroCatchCall:
    .functype ZeroCatchCall (i32, i32, i32, i32) -> ()
    # Arguments: shadow stack, unused saved slot, callback, state.
    # The managed shadow stack is passed by value. The LLVM stack in
    # linear memory, however, must be put back after skipping epilogues.
    .local i32
    global.get __stack_pointer
    local.set 4
    block
    try_table (catch zero_catch 0)
        local.get 0
        local.get 3
        local.get 2
        call_indirect __indirect_function_table, (i32, i32) -> ()
        return
    end_try_table
    end_block
    local.get 4
    global.set __stack_pointer
    end_function

    .section .text.ZeroCatchJump,"",@
    .globl ZeroCatchJump
ZeroCatchJump:
    .functype ZeroCatchJump (i32, i32) -> ()
    # No payload or allocation, even for an out-of-memory throw.
    throw zero_catch
    end_function
