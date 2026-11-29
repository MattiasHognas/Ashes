// expect: 55
// The handOff of arena_record_result_owned_field_moves_into_copy returned beside its state in a
// tuple: the reference-counted tuple copies the arena record element, retaining its fields, so the
// record's own reference to the joined pendingRootSlot is released once the record is copied.
type Frame =
    | bodyLabel: Str
    | parameterSlots: List((Str, Int))

type Loop =
    | name: Str
    | cached: Maybe(Int)

type Group =
    | tcoLoop: Maybe(Loop)
    | tcoLoopFrame: Maybe(Frame)

type State =
    | tcoState: Group
    | names: List(Str)

let stateTcoLoop (state: State) =
    (let group = state.tcoState
    in group.tcoLoop)

let stateTcoLoopFrame (state: State) =
    (let group = state.tcoState
    in group.tcoLoopFrame)

type Expr =
    | ExprVar(Str)
    | ExprNum(Int)

let recursive slotIn (name: Str) (entries: List((Str, Int))) =
    match entries with
        | [] -> None
        | (key, slot) :: rest ->
            if key == name
            then Some(slot)
            else slotIn(name)(rest)

let patternBindingRootSlot (name: Str) (loop: Loop) = loop.cached

let argumentRootSlotOf (argument: Expr) (state: State) =
    match (stateTcoLoopFrame(state), stateTcoLoop(state), argument) with
        | (Some(frame), Some(loop), ExprVar(name)) ->
            match slotIn(name)(frame.parameterSlots) with
                | Some(slot) -> Some(slot)
                | None -> patternBindingRootSlot(name)(loop)
        | _ -> None

type HandOff =
    | borrowsOnly: Bool
    | runtimeArgument: Bool
    | mayReach: Bool
    | borrowedReach: Bool
    | pendingRootSlot: Maybe(Int)

let handOff (argument: Expr) (state: State) =
    match (Ashes.Collection.List.length(state.names) > 3, argumentRootSlotOf(argument)(state), Ashes.Collection.List.length(state.names) > 5) with
        | (runtimeArgument, rootSlot, fresh) ->
            (HandOff(
                borrowsOnly = false,
                runtimeArgument = runtimeArgument,
                mayReach = rootSlot != None,
                borrowedReach = rootSlot != None && !fresh,
                pendingRootSlot = if runtimeArgument
                then None
                else rootSlot
            ), state)

let makeState (n: Int) =
    State(
        tcoState = Group(tcoLoop = Some(Loop(name = "l" + Ashes.Text.fromInt(n), cached = if n % 2 == 0
        then None
        else Some(n))), tcoLoopFrame = Some(Frame(bodyLabel = "body", parameterSlots = [("a", 0)]))),
        names = ["a" + Ashes.Text.fromInt(n)]
    )

let first (pair: (HandOff, State)) =
    match pair with
        | (handOff, _state) -> handOff

let score (handOff: HandOff) =
    match handOff.pendingRootSlot with
        | Some(slot) -> slot + 1
        | None ->
            if handOff.borrowedReach
            then 2
            else 3

let recursive loop (n: Int) (acc: Int) =
    if n == 0
    then acc
    else
        let state = makeState(n)
        in
            loop(n - 1)(acc + score(state
            |> handOff(ExprVar("z"))
            |> first) + score(state
            |> handOff(ExprVar("a"))
            |> first))
in
    0
    |> loop(10)
    |> Ashes.Text.fromInt
    |> Ashes.IO.print
