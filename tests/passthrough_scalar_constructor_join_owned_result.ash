// expect: 0 2002 3500
type Expr =
    | EVar(Str)
    | EQual(Str, Str)
    | ESpan(Int, Expr)
    | EInt(Int)

type Location =
    | Local(Int)
    | Global(Str)

type Binding =
    | name: Str
    | location: Location

type Frame =
    | slots: List(Int)
    | label: Str
    | cached: Maybe(Int)

type Tco =
    | frame: Maybe(Frame)
    | count: Int

type Lstate =
    | tco: Tco
    | bindings: List(Binding)
    | depth: Int

let recursive lookupBinding name bindings =
    match bindings with
        | [] -> None
        | (Binding { name = found } as binding) :: rest ->
            if found == name
            then Some(binding)
            else lookupBinding(name)(rest)

let recursive containsInt (x: Int) (xs: List(Int)) =
    match xs with
        | [] -> false
        | y :: rest -> y == x || containsInt(x)(rest)

let stateFrame (state: Lstate) =
    (let group = state.tco
    in group.frame)

let parameterSlotOfName (name: Str) (frame: Frame) (state: Lstate) =
    match lookupBinding(name)(state.bindings) with
        | Some(Binding { location = Local(slot) }) ->
            if containsInt(slot)(frame.slots)
            then Some(slot)
            else frame.cached
        | _ -> None

let recursive unspan (e: Expr) =
    match e with
        | ESpan(_, inner) -> unspan(inner)
        | _ -> e

let readSlot (argument: Expr) (state: Lstate) =
    match stateFrame(state) with
        | None -> None
        | Some(frame) ->
            match unspan(argument) with
                | EVar(name) -> parameterSlotOfName(name)(frame)(state)
                | EQual(owner, _field) -> parameterSlotOfName(owner)(frame)(state)
                | _ -> None

let childSlot (argument: Expr) (flag: Bool) (state: Lstate) =
    match unspan(argument) with
        | EQual(_owner, _field) ->
            if flag
            then Some(4)
            else readSlot(argument)(state)
        | _ -> readSlot(argument)(state)

let retainChild (argument: Expr) (n: Int) (state: Lstate) =
    match childSlot(argument)(n % 2 == 0)(state) with
        | Some(slot) ->
            if slot == 7
            then n
            else n + 1
        | None -> n

let mkState (k: Int) = Lstate(tco = Tco(frame = Some(Frame(slots = [1, 2, 3], label = "f" + Ashes.Text.fromInt(k), cached = Some(k))), count = k), bindings = [Binding(name = "a", location = Local(1)), Binding(name = "b", location = Local(2)), Binding(name = "g" + Ashes.Text.fromInt(k), location = Global("g"))], depth = k)

let childSlotByMatch (argument: Expr) (flag: Bool) (state: Lstate) =
    match flag with
        | true -> Some(3)
        | false -> readSlot(argument)(state)

let passAgain (n: Int) (state: Lstate) =
    match n % 3 with
        | 0 -> Some(n % 5)
        | _ -> childSlot(EVar("b"))(n % 2 == 0)(state)

type Kept =
    | slot: Maybe(Int)
    | round: Int

let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)("c" + Ashes.Text.fromInt(n) :: acc)

let slotValue (m: Maybe(Int)) =
    match m with
        | Some(s) -> s
        | None -> 0

let recursive sumSlots (xs: List(Maybe(Int))) (acc: Int) =
    match xs with
        | [] -> acc
        | m :: rest -> sumSlots(rest)(acc + slotValue(m))

let recursive sumKept (xs: List(Kept)) (acc: Int) =
    match xs with
        | [] -> acc
        | Kept { slot = m } :: rest -> sumKept(rest)(acc + slotValue(m))

let recursive loop (n: Int) (slots: List(Maybe(Int))) (kept: List(Kept)) (spent: Int) =
    if n == 0
    then
        Ashes.Text.fromInt(sumSlots(slots)(0)) + " " + Ashes.Text.fromInt(sumKept(kept)(0)) + " " + Ashes.Text.fromInt(spent)
    else
        let state = mkState(n)
        in
            let first = passAgain(n)(state)
            in
                let second = childSlotByMatch(EVar("a"))(n % 4 == 0)(state)
                in
                    let used = churn(1000)([])
                    in loop(n - 1)(slots)(Kept(slot = first, round = n) :: kept)(spent + used / 500 + slotValue(second))

0
|> loop(1000)([])([])
|> Ashes.IO.print
