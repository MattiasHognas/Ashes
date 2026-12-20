// expect: 2000 2000 1000 1000 1 2 a1 n1000 z0 a1
type Arg =
    | Named(Str)
    | Literal(Int)

type State =
    | names: List(Str)
    | depth: Int

let withNames value (state: State) = state with names = value

let recursive recordInline (arguments: List(Arg)) (state: State) =
    match arguments with
        | [] -> state
        | accumulator :: [] ->
            match accumulator with
                | Named(name) -> state with names = name :: state.names
                | _ -> state
        | _ :: rest -> recordInline(rest)(state)

let recursive recordViaCall (arguments: List(Arg)) (state: State) =
    match arguments with
        | [] -> state
        | accumulator :: [] ->
            match accumulator with
                | Named(name) -> withNames(name :: state.names)(state)
                | _ -> state
        | _ :: rest -> recordViaCall(rest)(state)

let recursive churn (count: Int) (acc: List(Str)) =
    if count == 0
    then Ashes.Collection.List.length(acc)
    else churn(count - 1)(["c" + Ashes.Text.fromInt(count)])

let fresh count = [Literal(count), Named("n" + Ashes.Text.fromInt(count))]

let kept count = [Named("x"), Literal(count)]

let recursive rounds record (count: Int) (total: Int) (arguments: Int -> List(Arg)) (state: State) =
    if count == 0
    then total
    else
        let routed =
            record(arguments(count))(state)
        in rounds(record)(count - 1)(total + Ashes.Collection.List.length(routed.names))(arguments)(state)

let firstName (state: State) =
    match state.names with
        | [] -> "none"
        | name :: _ -> name

let start = State(names = ["a" + Ashes.Text.fromInt(1)], depth = 0)

let late =
    recordInline(fresh(1000))(start)

let alias =
    recordViaCall(kept(7))(start)

let empty = recordInline([])(State(names = ["z" + Ashes.Text.fromInt(0)], depth = 1))

let spent = churn(1000)([])

Ashes.IO.print(
    Ashes.Text.fromInt(rounds(recordInline)(1000)(0)(fresh)(start)) + " " + Ashes.Text.fromInt(rounds(recordViaCall)(1000)(0)(fresh)(start)) + " " + Ashes.Text.fromInt(rounds(recordInline)(1000)(0)(kept)(start)) + " " + Ashes.Text.fromInt(rounds(recordViaCall)(1000)(0)(kept)(start)) + " " + Ashes.Text.fromInt(spent) + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(late.names)) + " " + firstName(alias) + " " + firstName(late) + " " + firstName(empty) + " " + firstName(start)
)
