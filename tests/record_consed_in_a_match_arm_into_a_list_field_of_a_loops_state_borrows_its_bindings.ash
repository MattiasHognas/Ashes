// expect: 25
type Binding =
    | name: Str
    | scheme: List(Int)

type State =
    | bindings: List(Binding)
    | total: Int

let recursive lowerItems (items: List(Str)) (state: State) =
    match items with
        | [] ->
            state.total + Ashes.Text.byteLength(state.bindings
            |> Ashes.Collection.List.map(given (x) -> x.name)
            |> Ashes.Text.join(","))
        | name :: rest ->
            lowerItems(rest)((state with bindings = (match state.total with
                | 0 -> state.bindings
                | _ -> Binding(name = name, scheme = [1, 2, 3]) :: state.bindings)))

let probe (n: Int) = lowerItems(["a" + Ashes.Text.fromInt(n), "b" + Ashes.Text.fromInt(n), "c" + Ashes.Text.fromInt(n + 1), "d" + Ashes.Text.fromInt(n)])(State(bindings = [], total = n))

Ashes.IO.print(probe(0) + probe(1) + probe(2))
