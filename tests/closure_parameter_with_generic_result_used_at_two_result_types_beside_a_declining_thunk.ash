// expect: 6393 3 g42 1000
// One generic function used at two result types in one loop: each copy releases or keeps the
// let-bound record as its own result type requires.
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

let count (t: Int) (s: State) = t + Ashes.Collection.List.length(s.names)

let same (t: Int) (s: State) = s

let recursive rounds (n: Int) (acc: Int) =
    if n == 0
    then acc
    else
        rounds(n - 1)(acc + step(n % 2 == 0)(count)(fresh(n)) + Ashes.Text.byteLength(n
        |> fresh
        |> step(n % 3 == 0)(same)
        |> nameOf))

let total = rounds(1000)(0)

let keptCount =
    41
    |> fresh
    |> step(true)(count)

let keptSame =
    42
    |> fresh
    |> step(false)(same)

let junk = churn(1000)([])

Ashes.IO.print(Ashes.Text.fromInt(total) + " " + Ashes.Text.fromInt(keptCount) + " " + nameOf(keptSame) + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(junk)))
