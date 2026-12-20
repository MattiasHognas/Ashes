// expect: 3000 3000 2000 1000 2:1:1:2 1:0:2:2 0:0:2:3 1:0:1:2 1
type Arg =
    | Named(Str)
    | Literal(Int)

type Group =
    | cache: List((Str, Int))
    | routed: List(Str)

type State =
    | group: Group
    | items: List(Str)
    | depth: Int

type Lowered =
    | state: State
    | temp: Int

let cacheOf (state: State) =
    (let group = state.group
    in group.cache)

let routedOf (state: State) =
    (let group = state.group
    in group.routed)

let withRouted value (state: State) =
    (let group = state.group
    in state with group = (group with routed = value))

let recursive lookup (key: Str) (cache: List((Str, Int))) =
    match cache with
        | [] -> None
        | (name, value) :: rest ->
            if name == key
            then Some(value)
            else lookup(key)(rest)

let recursive record (arguments: List(Arg)) (state: State) =
    match arguments with
        | [] -> state
        | accumulator :: [] ->
            match accumulator with
                | Named(name) -> withRouted(name :: routedOf(state))(state)
                | _ -> state
        | _ :: rest -> record(rest)(state)

let handsOver (label: Int) (count: Int) (state: State) = label + count > state.depth + 2

let viaState (arguments: List(Arg)) lower (state: State) =
    lower(Ashes.Collection.List.length(arguments))((state with depth = state.depth + 1))

let viaRouted (label: Int) lower (state: State) = lower(label)(state)

let generate (key: Str) (unrouted: State) lower (state: State) = lower(unrouted.depth)((state with group = (state.group with cache = (key, 1) :: cacheOf(state))))

let step (key: Str) (concrete: Bool) (arguments: List(Arg)) (lower: Int -> State -> Lowered) (state: State) =
    (let routed = record(arguments)(state)
    in
        match routed
        |> cacheOf
        |> lookup(key) with
            | Some(label) ->
                if concrete && handsOver(label)(Ashes.Collection.List.length(arguments))(state)
                then viaState(arguments)(lower)(state)
                else viaRouted(label)(lower)(routed)
            | None -> generate(key)(state)(lower)(routed))

let lowerWith (temp: Int) (state: State) = Lowered(state = state, temp = temp)

let recursive churn (count: Int) (acc: List(Str)) =
    if count == 0
    then Ashes.Collection.List.length(acc)
    else
        ["c" + Ashes.Text.fromInt(count)]
        |> Ashes.Collection.List.append(acc)
        |> churn(count - 1)

let start = State(group = Group(cache = [("k0", 1), ("k" + Ashes.Text.fromInt(1), 5)], routed = ["r" + Ashes.Text.fromInt(0)]), items = ["i" + Ashes.Text.fromInt(2)], depth = 0)

let arguments count = [Literal(count), Named("n" + Ashes.Text.fromInt(count))]

let recursive rounds (count: Int) (key: Str) (concrete: Bool) (total: Int) =
    if count == 0
    then total
    else
        match step(key)(concrete)(arguments(count))(lowerWith)(start) with
            | Lowered { state = state, temp = temp } ->
                rounds(count - 1)(key)(concrete)(total + temp + Ashes.Collection.List.length(routedOf(state)))

let describe (lowered: Lowered) =
    match lowered with
        | Lowered { state = state, temp = temp } ->
            Ashes.Text.fromInt(temp) + ":" + Ashes.Text.fromInt(state.depth) + ":" + Ashes.Text.fromInt(state
            |> routedOf
            |> Ashes.Collection.List.length) + ":" + Ashes.Text.fromInt(state
            |> cacheOf
            |> Ashes.Collection.List.length)

let dead =
    step("k1")(true)(arguments(1))(lowerWith)(start)

let kept =
    step("k0")(false)(arguments(2))(lowerWith)(start)

let generated =
    step("k9")(false)(arguments(3))(lowerWith)(start)

let aliased =
    step("k0")(false)(4
    |> arguments
    |> Ashes.Collection.List.reverse)(lowerWith)(start)

let spent = churn(1000)([])

Ashes.IO.print(
    Ashes.Text.fromInt(rounds(1000)("k1")(true)(0)) + " " + Ashes.Text.fromInt(rounds(1000)("k0")(false)(0)) + " " + Ashes.Text.fromInt(rounds(1000)("k9")(false)(0)) + " " + Ashes.Text.fromInt(spent) + " " + describe(dead) + " " + describe(kept) + " " + describe(generated) + " " + describe(aliased) + " " + Ashes.Text.fromInt(start
    |> routedOf
    |> Ashes.Collection.List.length)
)
