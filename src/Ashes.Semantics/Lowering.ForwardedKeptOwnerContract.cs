namespace Ashes.Semantics;

// `let forward n = captured(n)`: the function returns the call's result as it is and passes its own
// caller's request on in place of the one it would have made. That request named `forward`, so
// `captured` took it for another function's and kept its owners, and nobody released them. A function
// that offers nothing but what such a call hands over has no contract of its own: its callers ask with
// the call's, which the call then finds in the request passed on to it, and it answers them directly
// (GRC_NO_FORWARDEDKEPTOWNERCONTRACT).
public sealed partial class Lowering
{
    // The call each received bag was asked of, and the contract it was asked with.
    private readonly Dictionary<(List<IrInst> Body, int Slot), (int CallTemp, KeptOwnerContract Contract)> _keptOwnerContractsAsked = [];

    // The result temp of the call the function being finished passed its caller's request on to; -1
    // when there is none.
    private int _forwardedKeptOwnerCallTemp = -1;

    // The slot for a call's whole result, filled when the call answers this function's own request.
    // With that request replaced by the caller's it is never filled, and gives nothing to hand on.
    private bool HoldsForwardedCallsResultOnly(GeneralRcOwnedSlot owned)
        => _forwardedKeptOwnerCallTemp >= 0
            && _inst.OfType<IrInst.StoreLocal>().Where(store => store.Slot == owned.Slot).All(store =>
                store.Source == _forwardedKeptOwnerCallTemp || DefinitionOf(store.Source) is IrInst.LoadConstInt { Value: 0 });

    // `let through make n = make(n)`: the call is of a function parameter, asked with the contract that
    // names no one. The forwarder takes that one over too, so its callers ask with it and whatever
    // function `make` is answers them with an owner of any type (GRC_NO_FORWARDEDERASEDCONTRACT).
    private static bool ForwardedErasedContractEnabled =>
        Environment.GetEnvironmentVariable("GRC_NO_FORWARDEDERASEDCONTRACT") is null;

    private bool AnswersWithForwardedCallsContract(string label, List<GeneralRcOwnedSlot> lists)
    {
        if (Environment.GetEnvironmentVariable("GRC_NO_FORWARDEDKEPTOWNERCONTRACT") is not null
            || _forwardedKeptOwnerCallTemp < 0
            || lists is not [{ } bag]
            || !_keptOwnerContractsAsked.TryGetValue((_inst, bag.Slot), out (int CallTemp, KeptOwnerContract Contract) asked)
            || asked.CallTemp != _forwardedKeptOwnerCallTemp
            || (asked.Contract == ErasedKeptOwnerContract && !ForwardedErasedContractEnabled)
            || (_keptOwnerContracts.TryGetValue(label, out KeptOwnerContract? contract) && contract != asked.Contract))
        {
            return false;
        }

        _keptOwnerContracts[label] = asked.Contract;
        return true;
    }
}
