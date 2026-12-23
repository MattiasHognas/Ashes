namespace Ashes.Semantics;

// A callee this lowering cannot name whose result is a value of the contract's types (`let v = t(n)`,
// `t` a closure a generic function returned, yielding a record): the caller took the result for a
// borrowed one unless the closure's header said otherwise, and retained it. A generic closure whose
// body returns what an argument's call made (`given (u) -> if flag then f(x) else x`) has no such
// header, so the reference that call returned was never released. The call asks for the whole
// result: the generic closure passes the request on to the call it returns, the function making the
// value says in the mask that it handed it over, and the caller takes it as it is. A callee that
// leaves the mask clear is retained or copied as before (GRC_NO_UNKNOWNCALLEEVALUERESULTREQUEST).
public sealed partial class Lowering
{
    private int[]? UnknownCalleeValueResultRequest(TypeRef resultType)
        => Environment.GetEnvironmentVariable("GRC_NO_UNKNOWNCALLEEVALUERESULTREQUEST") is null
            && TupleResultPartsSignalEnabled
            && WholeResultHandOverEnabled
            && !_inCoroutineBody
            && IsGeneralRcValueType(resultType)
            ? []
            : null;
}
