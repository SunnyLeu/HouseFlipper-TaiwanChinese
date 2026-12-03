using HF1TW.Compatibility;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Newtonsoft.Json;

/// <summary>Reads the actual host CIL to verify the no-op formatting path without invoking the game.</summary>
static class TranslationBranchProof
{
    // Interpret the actual inspected no-op CIL path on synthetic strings. Any store
    // through the output reference, delegate/provider call or unmodelled opcode fails.
    /// <summary>Traces a controlled input through the verified native formatting branch without invoking the host or its parameter provider.</summary>
    /// <param name="method">The inspected native method to interpret.</param>
    /// <param name="input">The controlled input supplied to that method.</param>
    /// <returns>The method identity, canonical digest and observations from the successfully replayed no-op path.</returns>
    /// <remarks>The replay records visited instructions and recognized calls. A write through the output reference or an unexpected provider call invalidates this proof.</remarks>
    /// <exception cref="System.Exception">An instruction or call does not match the supported no-op path.</exception>
    static object Replay(MethodDefinition method, string input)
    {
        var stack = new Stack<object?>(); var locals = new object?[method.Body.Variables.Count];
        var visited = new List<int>(); int calls = 0; var instruction = method.Body.Instructions[0];
        bool Truth(object? value) => value is int i ? i != 0 : value != null;
        for (int step = 0; step < 128; step++)
        {
            visited.Add(instruction.Offset); var next = instruction.Next;
            switch (instruction.OpCode.Code)
            {
                case Code.Ldarg_0: stack.Push(input); break;
                case Code.Ldind_Ref: break;
                case Code.Ldnull: stack.Push(null); break;
                case Code.Ldstr: stack.Push((string)instruction.Operand); break;
                case Code.Ldc_I4_0: stack.Push(0); break;
                case Code.Ldc_I4_1: stack.Push(1); break;
                case Code.Ldloc_0: stack.Push(locals[0]); break;
                case Code.Ldloc_1: stack.Push(locals[1]); break;
                case Code.Ldloc_2: stack.Push(locals[2]); break;
                case Code.Ldloc_3: stack.Push(locals[3]); break;
                case Code.Ldloc_S: stack.Push(locals[((VariableDefinition)instruction.Operand).Index]); break;
                case Code.Stloc_0: locals[0] = stack.Pop(); break;
                case Code.Stloc_1: locals[1] = stack.Pop(); break;
                case Code.Stloc_2: locals[2] = stack.Pop(); break;
                case Code.Stloc_3: locals[3] = stack.Pop(); break;
                case Code.Stloc_S: locals[((VariableDefinition)instruction.Operand).Index] = stack.Pop(); break;
                case Code.Br: case Code.Br_S: next = (Instruction)instruction.Operand; break;
                case Code.Brtrue: case Code.Brtrue_S: if (Truth(stack.Pop())) next = (Instruction)instruction.Operand; break;
                case Code.Brfalse: case Code.Brfalse_S: if (!Truth(stack.Pop())) next = (Instruction)instruction.Operand; break;
                case Code.Blt:
                case Code.Blt_S:
                case Code.Bge:
                case Code.Bge_S:
                    int right = (int)stack.Pop()!, left = (int)stack.Pop()!;
                    bool branch = instruction.OpCode.Code == Code.Blt || instruction.OpCode.Code == Code.Blt_S ? left < right : left >= right;
                    if (branch) next = (Instruction)instruction.Operand; break;
                case Code.Callvirt:
                    var call = (MethodReference)instruction.Operand;
                    if (call.DeclaringType.FullName != "System.String") throw new Exception("Unexpected provider call: " + call.FullName);
                    ++calls;
                    if (call.Name == "get_Length") stack.Push(((string)stack.Pop()!).Length);
                    else if (call.Name == "IndexOf")
                    {
                        int start = call.Parameters.Count == 2 ? (int)stack.Pop()! : 0;
                        string needle = (string)stack.Pop()!, value = (string)stack.Pop()!;
                        stack.Push(value.IndexOf(needle, start, StringComparison.CurrentCulture));
                    }
                    else throw new Exception("Unproven string operation: " + call.FullName);
                    break;
                case Code.Ret:
                    if (method.ReturnType.FullName == "System.String" && (string?)stack.Pop() != input) throw new Exception("No-op return changed");
                    return new { method = method.FullName, canonicalSha256 = CanonicalAssembly.MethodHash(method), input = "SYNTHETIC TEST ONLY: " + input, visitedOffsets = visited, stringCalls = calls, outputWrites = 0, providerCalls = 0 };
                default: throw new Exception("Unproven no-op opcode: " + instruction);
            }
            instruction = next ?? throw new Exception("Missing return");
        }
        throw new Exception("No-op proof step bound");
    }
    /// <summary>Replay the inspected parameter and platform methods on representative strings and retain their method identities.</summary>
    /// <param name="root">The external workspace used to save the observation.</param>
    /// <param name="game">The licensed installation supplying the read-only host assembly.</param>
    internal static void Run(string root, string game)
    {
        using var assembly = AssemblyDefinition.ReadAssembly(Path.Combine(game, "HouseFlipper_Data/Managed/Assembly-CSharp.dll"));
        var contract = TranslationQueryContract.Inspect(assembly); var proofs = new List<object>();
        foreach (string input in new[] { "SYNTHETIC ordinary text", "SYNTHETIC position {0}", "SYNTHETIC \r\n \u00d7 {0} {1}" })
            foreach (string role in new[] { "parameterBody", "platform" }) proofs.Add(Replay(contract.Methods[role], input));
        File.WriteAllText(Path.Combine(root, "artifacts/translation-cil-proof.json"), JsonConvert.SerializeObject(new { boundary = "ACTUAL CIL; SYNTHETIC INPUT INTERPRETATION; NO GAME EXECUTION", proofs }, Formatting.Indented));
    }
}
