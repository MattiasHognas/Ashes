// expect: 5 _;Libx(Stbx);Licx(Stcx);Liax(Stax); _;Liby(Stby);Licy(Stcy);Liay(Stay); 1000
// A loop conses a record holding a list element's matched annotation onto its accumulator while its other parameter takes a part of a call's tuple result; the slots are read after 1,000 further allocations. Beside a used declining helper.
type Ty =
    | TyNamed(Str)
    | TyApplied(Str, List(Ty))
    deriving {Eq, Show}

type Slot =
    | annotation: Maybe(Ty)
    | tag: Int

let recursive split (annotation: Maybe(Ty)) (entries: List((Int, Maybe(Ty)))) (matching: List((Int, Maybe(Ty)))) (others: List((Int, Maybe(Ty)))) =
    match entries with
        | [] -> (matching, others)
        | (index, candidate) :: rest ->
            if candidate == annotation
            then split(annotation)(rest)((index, candidate) :: matching)(others)
            else split(annotation)(rest)(matching)((index, candidate) :: others)

let recursive slots (entries: List((Int, Maybe(Ty)))) (reversed: List(Slot)) =
    match entries with
        | [] -> Some(reversed)
        | (_index, annotation) :: _rest ->
            match split(annotation)(entries)([])([]) with
                | (_matching, others) -> slots(others)(Slot(annotation = annotation, tag = 0) :: reversed)

let mkTy u =
    [TyNamed("St" + u)]
    |> TyApplied("Li" + u)
    |> Some

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)("c" + Ashes.Text.fromInt(n) :: acc)

let recursive tyText ty =
    match ty with
        | TyNamed(n) -> n
        | TyApplied(n, args) -> n + "(" + argsText(args) + ")"
and argsText args =
    match args with
        | [] -> ""
        | a :: rest -> tyText(a) + argsText(rest)

let recursive slotsText ss =
    match ss with
        | [] -> ""
        | Slot { annotation = Some(t) } :: rest -> tyText(t) + ";" + slotsText(rest)
        | Slot { annotation = None } :: rest -> "_;" + slotsText(rest)

let build k = slots([(0, mkTy("a" + k)), (1, mkTy("b" + k)), (2, mkTy("a" + k)), (3, None), (4, mkTy("c" + k))])([])

let kept = build("x")

let junk = churn(1000)([])

let again =
    match build("y") with
        | Some(ss) -> slotsText(ss)
        | None -> "none"

let shown =
    match kept with
        | Some(ss) -> slotsText(ss)
        | None -> "none"

let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

Ashes.IO.print(Ashes.Text.fromInt(Ashes.Text.byteLength(usedThunk(0) + "")) + " " + shown + " " + again + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(junk)))
