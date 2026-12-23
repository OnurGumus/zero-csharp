using Mono.Cecil;

namespace ZeroBitcode;

static class ProofReference
{
    // fsc only looks at the first Conditional on a method. Keep the
    // CONTRACTS_FULL condition in this compiler-only copy so Assert and
    // Assume survive without selecting a different #if DEBUG branch.
    public static void Write(string input, string output)
    {
        using var module = ModuleDefinition.ReadModule(input);
        var contract = module.GetType("System.Diagnostics.Contracts.Contract");
        foreach (var method in contract.Methods)
        {
            var conditions = method.CustomAttributes.Where(a =>
                a.AttributeType.FullName == "System.Diagnostics.ConditionalAttribute").ToArray();
            if (!conditions.Any(a => (string)a.ConstructorArguments[0].Value == "CONTRACTS_FULL"))
                continue;
            foreach (var condition in conditions)
                if ((string)condition.ConstructorArguments[0].Value == "DEBUG")
                    method.CustomAttributes.Remove(condition);
        }
        module.Write(output);
    }
}
