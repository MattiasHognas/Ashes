// expect: 6789 x g425 c1 alias!
// A generic helper whose closure captures a function of a type variable is applied only through two
// top-level aliases of it: an alias that is read keeps the helper reachable for the closure data gate
type State =
    | names: List(Str)
    | depth: Int

type Holder =
    | held: State
    | tag: Int

let fresh (k: Int) = State(names = ["a" + Ashes.Text.fromInt(k)], depth = k)

let grow (state: State) = state with names = "g" + Ashes.Text.fromInt(state.depth) :: state.names

let step (flag: Bool) (lower: Int -> State -> Int -> Str) (state: State) =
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

let part (t: Int) (s: State) = s.names

let later (t: Int) (s: State) =
    given (u: Int) -> nameOf(s) + Ashes.Text.fromInt(u + t)

let recursive rounds (n: Int) (acc: Int) =
    if n == 0
    then acc
    else
        rounds(n - 1)(acc + Ashes.Text.byteLength(step(n % 3 == 0)(later)(fresh(n))(n)))

let total = rounds(1000)(0)

let keptPart = ["x"]

let keptLater =
    42
    |> fresh
    |> step(false)(later)

let junk = churn(1000)([])

let thunk f x =
    given (_u) -> f(x)

let alias = thunk

let aliasAgain = alias

let viaAlias =
    aliasAgain(given (s: Str) -> s + "!")("alias")(0)

Ashes.IO.print(Ashes.Text.fromInt(total) + " " + headOf(keptPart) + " " + keptLater(5) + " " + headOf(junk) + " " + viaAlias)
