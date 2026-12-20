// expect: 7786 g41 g42 1000
// The closure parameter returns the let-bound record itself, typed and through a generic closure
// that returns its borrowed argument as it is: the copy at State keeps the record for the result,
// which is read after further allocations.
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

let same (t: Int) (s: State) = s

let pick t s = s

let recursive rounds (n: Int) (acc: Int) =
    if n == 0
    then acc
    else
        rounds(n - 1)(acc + Ashes.Text.byteLength(n
        |> fresh
        |> step(n % 2 == 0)(same)
        |> nameOf) + Ashes.Text.byteLength(n
        |> fresh
        |> step(n % 3 == 0)(pick)
        |> nameOf))

let total = rounds(1000)(0)

let kept =
    41
    |> fresh
    |> step(true)(same)

let keptGeneric =
    42
    |> fresh
    |> step(false)(pick)

let junk = churn(1000)([])

Ashes.IO.print(Ashes.Text.fromInt(total) + " " + nameOf(kept) + " " + nameOf(keptGeneric) + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(junk)))
