using Ashes.Frontend;

namespace Ashes.Semantics;

/// <summary>
/// A closure whose result is the result of a closure it captured, returned as it is with its
/// caller's request forwarded (`let pick f xs = f(xs)`), returns exactly what that closure returns:
/// a reference-counted result handed over owned when the captured closure hands one over. Its own
/// body cannot say so (the result's type is a variable there), so the closure object takes the
/// result-ownership bits of the captured closure when it is built. Without them a caller read the
/// forwarder's clear bits, took the owned result for an arena or borrowed one, and copied or retained
/// it, leaking the whole result.
/// </summary>
public sealed partial class Lowering
{
    private static bool ForwarderResultBitsEnabled
        => Environment.GetEnvironmentVariable("GRC_NO_FORWARDERRESULTBITS") is null;

    private const long ForwardedResultOwnershipBits = unchecked((long)((1UL << 63) | (1UL << 60)));

    // Per forwarding closure label, the environment index of the captured closure it forwards to.
    private readonly Dictionary<string, int> _forwardedClosureEnvIndexByLabel = new(StringComparer.Ordinal);

    private void NoteForwardedClosureResultBits(string label, IrInst.CallClosure call, TypeRef resultType)
    {
        if (ForwardedClosureEnvIndex(call, resultType) is int index)
        {
            _forwardedClosureEnvIndexByLabel[label] = index;
        }
    }

    // The environment index of the captured closure a call forwarding its caller's request applies,
    // when the forwarding closure is to take that closure's result-ownership bits.
    private int? ForwardedClosureEnvIndex(IrInst.CallClosure call, TypeRef resultType)
    {
        if (!ForwarderResultBitsEnabled || Prune(resultType) is not TypeRef.TVar)
        {
            return null;
        }

        int temp = call.ClosureTemp;
        for (int depth = 0; depth < 8; depth++)
        {
            switch (DefinitionOf(temp))
            {
                case IrInst.Borrow borrow:
                    temp = borrow.SourceTemp;
                    continue;
                case IrInst.LoadEnv load:
                    return load.Index;
                default:
                    return null;
            }
        }

        return null;
    }

    // A forwarder taking the captured closure's bits must hand that closure exactly its caller's
    // word: a caller reads the inherited bits as the captured closure's answer to its own request.
    // The forwarder's own arena request, kept beside a caller's request for the result whole, had the
    // captured closure answer with an arena copy that the inherited owned bit then handed over as
    // owned, in a region the caller reclaimed (GRC_NO_TRANSPARENTFORWARDERWORD).
    private bool ForwardsCallerWordAsIs(IrInst.CallClosure call, TypeRef resultType)
        => Environment.GetEnvironmentVariable("GRC_NO_TRANSPARENTFORWARDERWORD") is null
            && ForwardedClosureEnvIndex(call, resultType) is not null;

    /// <summary>
    /// A list result whose elements only the generic deep copy rebuilds (a list of tuples), of a call
    /// whose last stage is a forwarding closure or unknown: the closure's result-ownership bit says
    /// whether the result is handed over owned, so it is read at run time and an owned result adopted
    /// instead of being taken for a borrowed one.
    /// </summary>
    private bool ForwardedListResultOwnedAtRunTime(Expr rootExpr, int argumentCount, TypeRef resultType)
        => ForwarderResultBitsEnabled
            && GeneralRcEnabled
            && rootExpr is not Expr.Lambda
            && !(_tcoCtx is { } tco && IsTcoSelfCallRoot(rootExpr, tco))
            && Prune(resultType) is TypeRef.TList list
            && !CanArenaReset(Prune(list.Element))
            && CanEmitRuntimeManagedListElementDeepCopy(list.Element)
            && (!FinalStageLabelResolves(rootExpr, argumentCount) && !IsGenericResultSchemeRoot(rootExpr, argumentCount)
                || TryGetFinalStageLabel(rootExpr, argumentCount, out string finalLabel)
                    && _forwardedClosureEnvIndexByLabel.ContainsKey(finalLabel));

    // An unresolved root whose scheme gives the saturated call a quantified type variable as its
    // result (`foldLeft(prepend)([])(map)`, `foldLeft` captured into an element specialization):
    // its final stage is generic code, whose closure carries no result bits even when it hands its
    // result over owned, so clear bits do not say the result is borrowed. Reading them retained the
    // owned list a second time (GRC_NO_GENERICSCHEMEFORWARDEDREAD keeps the run-time read).
    private bool IsGenericResultSchemeRoot(Expr rootExpr, int argumentCount)
        => Environment.GetEnvironmentVariable("GRC_NO_GENERICSCHEMEFORWARDEDREAD") is null
            && SchemeResultType(rootExpr, argumentCount) is { Quantified: true };

    // What the scheme of a named function gives a call with this many arguments, and whether that is
    // one of its own type variables; null for a callee without a scheme.
    private (TypeRef Type, bool Quantified)? SchemeResultType(Expr rootExpr, int argumentCount)
    {
        TypeScheme? scheme = (rootExpr switch
        {
            Expr.Var variable => Lookup(variable.Name),
            Expr.QualifiedVar qualified => LookupQualifiedValue(qualified),
            _ => null,
        }) switch
        {
            Binding.Scheme bound => bound.S,
            Binding.EnvScheme bound => bound.S,
            _ => null,
        };
        if (scheme is null)
        {
            return null;
        }

        TypeRef cursor = scheme.Body;
        for (int index = 0; index < argumentCount; index++)
        {
            if (Prune(cursor) is not TypeRef.TFun fun)
            {
                return null;
            }

            cursor = fun.Ret;
        }

        cursor = Prune(cursor);
        return (cursor, cursor is TypeRef.TVar result && scheme.Quantified.Any(variable => variable.Id == result.Id));
    }

    private bool TryGetFinalStageLabel(Expr rootExpr, int argumentCount, out string label)
    {
        if (!TryResolveKnownFunctionLabel(rootExpr, out label))
        {
            return false;
        }

        for (int stage = 1; stage < argumentCount; stage++)
        {
            if (!_functionReturnedClosureLabels.TryGetValue(label, out string? nextLabel))
            {
                return false;
            }

            label = nextLabel;
        }

        return true;
    }

    // After the closure object of a forwarding closure is built: its header takes the captured
    // closure's result-ownership bits, read from the value stored into the environment.
    private void InheritForwardedClosureResultBits(string label, int closureTemp, int envPtrTemp, bool returnsRuntimeManaged)
    {
        if (returnsRuntimeManaged
            || !_forwardedClosureEnvIndexByLabel.TryGetValue(label, out int index)
            || envPtrTemp < 0)
        {
            return;
        }

        int storeIndex = _inst.FindLastIndex(instruction => instruction is IrInst.StoreMemOffset store
            && store.BasePtr == envPtrTemp
            && store.OffsetBytes == index * 8);
        if (storeIndex < 0 || _inst[storeIndex] is not IrInst.StoreMemOffset stored)
        {
            return;
        }

        int forwardedHeader = NewTemp();
        Emit(new IrInst.LoadMemOffset(forwardedHeader, stored.Source, 16));
        int bitsTemp = NewTemp();
        Emit(new IrInst.LoadConstInt(bitsTemp, ForwardedResultOwnershipBits));
        int inheritedTemp = NewTemp();
        Emit(new IrInst.AndInt(inheritedTemp, forwardedHeader, bitsTemp));
        int ownHeader = NewTemp();
        Emit(new IrInst.LoadMemOffset(ownHeader, closureTemp, 16));
        int headerTemp = NewTemp();
        Emit(new IrInst.OrInt(headerTemp, ownHeader, inheritedTemp));
        Emit(new IrInst.StoreMemOffset(closureTemp, 16, headerTemp));
    }
}
