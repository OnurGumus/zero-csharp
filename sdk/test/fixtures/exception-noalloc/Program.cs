static class Program
{
    static int value;

    static void ScopeOnly()
    {
        using var scope = Temporary.Open();
        value++;
    }

    // An async step's builder catch already runs under Catch.RunStep.
    // Spell out MoveNext so the attributes apply to the step itself.
    struct Step : System.Runtime.CompilerServices.IAsyncStateMachine
    {
        public void SetStateMachine(System.Runtime.CompilerServices.IAsyncStateMachine machine) { }

        [NoAlloc, NoLock]
        public void MoveNext()
        {
            var builder = System.Runtime.CompilerServices.AsyncVoidMethodBuilder.Create();
            try { value++; }
            catch (System.Exception e) { builder.SetException(e); }
        }
    }

    [HandlerSafe("Already initialized", "ExceptionRegion.Protect")]
    static void AcceptedSetup()
    {
        try { value = 1; }
        finally { value++; }
    }

    [NoLock]
    static void WaitChecked() => AcceptedSetup();

    static void Work()
    {
#if !NATIVE_ONLY || BFLAT
        try { value = 1; }
        finally { value++; }
#else
        value = 1;
#endif
    }

    [NoAlloc]
    static void Checked() => Work();

    static int Main()
    {
        Checked();
        return value == 2 ? 0 : 1;
    }
}
