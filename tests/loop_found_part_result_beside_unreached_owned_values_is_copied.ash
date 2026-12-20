// expect: b7 c8 none 1000
// A loop returning `Some(bindingName)`, a name matched out of its list parameter, beside owned values
// its result does not reach (resolved types compared on the way): the part duplicate the arena Some
// holds is released behind an arena copy of the result. The lists are fresh and released after each
// call; the results are read after 1,000 further allocations.
// A loop function whose Maybe result reaches its owned values only through part duplicates
// keeps the result in the arena; its callers must not take it as reference-counted and reclaim
// the arena before comparing it with None.
import Ashes.Collection.Map
type Ty =
    | TInt
    | TUInt(Int)
    | TList(Ty)
    | TTuple(List(Ty))
    | TFun(Ty, Ty, Maybe(Ty))
    | TVar(Int)
    | TNamed(Int, Str, List(Ty))
    deriving {Eq, Show}

type FnGroup =
    | activeTraitMethods: List((Str, Ty, Str, Str))
    | depth: Int

type St =
    | reversed: List(Int)
    | substitution: MapTree(Int, Ty)
    | nextTemp: Int
    | functionState: FnGroup

let stateActiveTraitMethods (state: St) =
    (let group = state.functionState
    in group.activeTraitMethods)

let recursive applyIn (substitution: MapTree(Int, Ty)) (t: Ty) =
    match t with
        | TVar(id) ->
            match Ashes.Collection.Map.getInt(id)(substitution) with
                | Some(bound) -> applyIn(substitution)(bound)
                | None -> t
        | TList(element) ->
            element
            |> applyIn(substitution)
            |> TList
        | other -> other

let resolveType state semanticType =
    match state with
        | St { substitution = substitution } -> applyIn(substitution)(semanticType)

let recursive activeTraitMethod (traitName: Str) (typeArgument: Ty) (methodName: Str) (state: St) (entries: List((Str, Ty, Str, Str))) =
    match entries with
        | [] -> None
        | (entryTrait, entryType, entryMethod, bindingName) :: rest ->
            if entryTrait == traitName && entryMethod == methodName && resolveType(state)(entryType) == resolveType(state)(typeArgument)
            then Some(bindingName)
            else activeTraitMethod(traitName)(typeArgument)(methodName)(state)(rest)

let sortedTraitMethodNames (traitName: Str) (state: St) =
    if traitName == "z"
    then []
    else [traitName + "m", "q"]

let hasActiveTraitEvidence (traitName: Str) (typeArgument: Ty) (state: St) =
    match sortedTraitMethodNames(traitName)(state) with
        | [] -> false
        | methodName :: _rest ->
            activeTraitMethod(traitName)(typeArgument)(methodName)(state)(stateActiveTraitMethods(state)) != None

let entriesOf (n: Int) = [("Ord", TVar(5), "Ordm", "b" + Ashes.Text.fromInt(n)), ("Eq", TInt, "Eqm", "c" + Ashes.Text.fromInt(n))]

let subst =
    Ashes.Collection.Map.empty
    |> Ashes.Collection.Map.setInt(1)(TInt)
    |> Ashes.Collection.Map.setInt(2)(TVar(1))

let st = St(reversed = [1, 2], substitution = subst, nextTemp = 3, functionState = FnGroup(activeTraitMethods = [], depth = 0))

let recursive churn (i: Int) (acc: List(Str)) =
    if i == 0
    then Ashes.Collection.List.length(acc)
    else churn(i - 1)(Ashes.Text.fromInt(i) :: acc)

let show (m: Maybe(Str)) =
    match m with
        | Some(s) -> s
        | None -> "none"

let first =
    7
    |> entriesOf
    |> activeTraitMethod("Ord")(TVar(5))("Ordm")(st)

let second =
    8
    |> entriesOf
    |> activeTraitMethod("Eq")(TVar(2))("Eqm")(st)

let third =
    9
    |> entriesOf
    |> activeTraitMethod("Eq")(TVar(9))("Eqm")(st)

let churned = churn(1000)([])

Ashes.IO.print(show(first) + " " + show(second) + " " + show(third) + " " + Ashes.Text.fromInt(churned))
