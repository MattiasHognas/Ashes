// expect: 7786 g41 g42 1000
// The closure parameter returns a field of the let-bound record, typed and through a generic
// closure: the copy at List(Str) keeps the field alive for the result, read after further allocations.
// An unused declining helper sits beside it.
type State =
    | names: List(Str)
    | depth: Int

type Holder =
    | held: State
    | tag: Int

let fresh (k: Int) = State(names = ["a" + Ashes.Text.fromInt(k)], depth = k)

let grow (state: State) = state with names = "g" + Ashes.Text.fromInt(state.depth) :: state.names

let step (flag: Bool) lower (state: State) =
    (let routed = grow(state)
    in
        if flag
        then lower(1)(routed)
        else lower(0)(routed))

let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then acc
    else churn(n - 1)("c" + Ashes.Text.fromInt(n) :: acc)

let headOf (names: List(Str)) =
    match names with
        | [] -> "none"
        | h :: _ -> h

let nameOf (s: State) = headOf(s.names)

let thunk f x =
    given (_u) -> f(x)

let part (t: Int) (s: State) = s.names

let pickPart t s = s.names

let recursive rounds (n: Int) (acc: Int) =
    if n == 0
    then acc
    else
        rounds(n - 1)(acc + Ashes.Text.byteLength(n
        |> fresh
        |> step(n % 2 == 0)(part)
        |> headOf) + Ashes.Text.byteLength(n
        |> fresh
        |> step(n % 3 == 0)(pickPart)
        |> headOf))

let total = rounds(1000)(0)

let keptPart =
    41
    |> fresh
    |> step(true)(part)

let keptGeneric =
    42
    |> fresh
    |> step(false)(pickPart)

let junk = churn(1000)([])

Ashes.IO.print(Ashes.Text.fromInt(total) + " " + headOf(keptPart) + " " + headOf(keptGeneric) + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(junk)))
