using Mono.Cecil;
using Mono.Cecil.Cil;

// Interprets the inspected platform method, never invokes the game assembly.
// PC / Any are the observations required by the production hook, not guessed
// values for an arbitrary provider or an untested console specialization.
/// <summary>Interprets the verified PC specialization branch from the host image with controlled string input.</summary>
internal static class PcBranchReplay
{
    /// <summary>Interpret the inspected platform method on a controlled input; reject an unmodeled opcode or call and report the executed step count.</summary>
    /// <param name="method">The native method body read from the selected host assembly.</param>
    /// <param name="input">The candidate text sent through the inspected branch.</param>
    /// <param name="steps">Receives the number of interpreted instructions.</param>
    /// <returns>The string returned by the bounded replay of that branch.</returns>
    /// <remarks>The interpreter handles only the verified shape used by the PC / Any scenario. It never executes the inspected assembly or substitutes values for arbitrary host calls.</remarks>
    /// <exception cref="System.InvalidOperationException">An opcode, call, fallback or execution bound falls outside the verified branch.</exception>
    internal static string Execute(MethodDefinition method, string input, out int steps)
    {
        var stack = new Stack<object?>(); var locals = new object?[method.Body.Variables.Count]; object?[] args = { input, null };
        Instruction? at = method.Body.Instructions[0]; steps = 0;
        bool Truth(object? value) => value is bool b ? b : value is int n ? n != 0 : value != null;
        while (at != null && ++steps <= 256)
        {
            Instruction? next = at.Next;
            switch (at.OpCode.Code)
            {
                case Code.Ldarg_0: stack.Push(args[0]); break;
                case Code.Ldarg_1: stack.Push(args[1]); break;
                case Code.Starg_S: args[((ParameterDefinition)at.Operand).Index] = stack.Pop(); break;
                case Code.Ldstr: stack.Push((string)at.Operand); break;
                case Code.Ldsfld: stack.Push("SYNTHETIC OBSERVED PC PROVIDER"); break;
                case Code.Ldc_I4_0: stack.Push(0); break;
                case Code.Ldloc_0: case Code.Ldloc_1: case Code.Ldloc_2: case Code.Ldloc_3: stack.Push(locals[(int)at.OpCode.Code - (int)Code.Ldloc_0]); break;
                case Code.Stloc_0: case Code.Stloc_1: case Code.Stloc_2: case Code.Stloc_3: locals[(int)at.OpCode.Code - (int)Code.Stloc_0] = stack.Pop(); break;
                case Code.Ldloc_S: stack.Push(locals[((VariableDefinition)at.Operand).Index]); break;
                case Code.Stloc_S: locals[((VariableDefinition)at.Operand).Index] = stack.Pop(); break;
                case Code.Br: case Code.Br_S: next = (Instruction)at.Operand; break;
                case Code.Brtrue: case Code.Brtrue_S: if (Truth(stack.Pop())) next = (Instruction)at.Operand; break;
                case Code.Brfalse: case Code.Brfalse_S: if (!Truth(stack.Pop())) next = (Instruction)at.Operand; break;
                case Code.Bge:
                case Code.Bge_S:
                    int greaterRight = (int)stack.Pop()!, greaterLeft = (int)stack.Pop()!; if (greaterLeft >= greaterRight) next = (Instruction)at.Operand; break;
                case Code.Add:
                case Code.Sub:
                    int right = (int)stack.Pop()!, left = (int)stack.Pop()!; stack.Push(at.OpCode.Code == Code.Add ? left + right : left - right); break;
                case Code.Call:
                case Code.Callvirt:
                    var call = (MethodReference)at.Operand;
                    if (call.DeclaringType.FullName == "System.String")
                    {
                        if (call.Name == "IsNullOrEmpty") stack.Push(string.IsNullOrEmpty((string?)stack.Pop()));
                        else if (call.Name == "get_Length") stack.Push(((string)stack.Pop()!).Length);
                        else if (call.Name == "op_Inequality") { string? b = (string?)stack.Pop(), a = (string?)stack.Pop(); stack.Push(a != b); }
                        else if (call.Name == "Concat") { string c = (string)stack.Pop()!, b = (string)stack.Pop()!, a = (string)stack.Pop()!; stack.Push(a + b + c); }
                        else if (call.Name == "IndexOf") { int start = call.Parameters.Count == 2 ? (int)stack.Pop()! : 0; string part = (string)stack.Pop()!, text = (string)stack.Pop()!; stack.Push(text.IndexOf(part, start, StringComparison.CurrentCulture)); }
                        else if (call.Name == "Substring") { int length = (int)stack.Pop()!, start = (int)stack.Pop()!; stack.Push(((string)stack.Pop()!).Substring(start, length)); }
                        else throw new InvalidOperationException("UnprovenPcStringOperation:" + call.FullName);
                    }
                    else if (call.DeclaringType.Scope == method.Module && call.ReturnType.FullName == "System.String" && call.Parameters.Count <= 1)
                    {
                        if (call.Parameters.Count == 1) { if ((string?)stack.Pop() != "PC") throw new InvalidOperationException("PcReplayUnknownFallback"); stack.Pop(); stack.Push("Any"); }
                        else { stack.Pop(); stack.Push("PC"); }
                    }
                    else throw new InvalidOperationException("UnprovenPcCall:" + call.FullName);
                    break;
                case Code.Ret: return (string)stack.Pop()!;
                default: throw new InvalidOperationException("UnprovenPcInstruction:" + at);
            }
            at = next;
        }
        throw new InvalidOperationException("PcReplayBound");
    }
}
