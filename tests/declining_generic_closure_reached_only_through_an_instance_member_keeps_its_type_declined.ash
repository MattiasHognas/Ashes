// expect: 6789 x g425 c1 trait!
// A generic helper whose closure captures a function of a type variable is reachable only as the
// result of an instance member: the closure data gate still counts it
capability Maker(a) =
    | maker : a -> (Str -> Str) -> Str -> Int -> Str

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

provide Maker(Int) =
    | maker =
        given (_k) -> thunk

let viaTrait =
    Maker.maker(1)(given (s: Str) -> s + "!")("trait")(0)

Ashes.IO.print(Ashes.Text.fromInt(total) + " " + headOf(keptPart) + " " + keptLater(5) + " " + headOf(junk) + " " + viaTrait)
