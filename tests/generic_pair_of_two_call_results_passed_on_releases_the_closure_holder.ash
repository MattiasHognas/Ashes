// expect: 14 28 12 6abc 14 0 58 116 5800000 28 2893
// A generic function pairing what its two arguments return, called where its result is an argument
// itself: whether it is compiled for the types at hand is decided once its first argument is known
// and the second is not, so the shared body ran, which cannot tell a counted constructor holding a
// closure from any other word and left it to nobody. A constructor, a constructor beside its list,
// three results, and a call in a function of its own, over 0, 1, 2 and 100,000 rounds, with a pair
// kept across further allocations.
type Action =
    | Action(Int -> Int)

let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then acc
    else churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let recursive sumLen (xs: List(Str)) =
    match xs with
        | [] -> 0
        | h :: r -> Ashes.Text.byteLength(h) + sumLen(r)

let holder v =
    (let names = churn(10)([])
    in
        Action(given (x) -> x + sumLen(names)))

let beside v =
    (let names = churn(4)([])
    in
        (Action(given (x) -> x + sumLen(names)), names))

let pairUp f g = (f(0), g(0))

let threeOf f g h = (f(0), g(0), h(0))

let use a =
    match a with
        | Action(f) -> f(1)

let useBeside p =
    match p with
        | (Action(f), ns) -> f(1) + sumLen(ns)

let usePair p =
    match p with
        | (a, b) -> use(a) + b

let useBoth p =
    match p with
        | (a, b) -> use(a) + use(b) + 2

let useBesidePair p =
    match p with
        | (a, b) -> useBeside(a) + b

let useThree p =
    match p with
        | (n, a, s) -> Ashes.Text.fromInt(n + use(a) - 12) + s

let viaCall v =
    (given (w) -> 2)
    |> pairUp(holder)
    |> usePair

let recursive loop (n: Int) (acc: Int) =
    if n == 0
    then acc
    else
        loop(n - 1)(acc + usePair(pairUp(holder)(given (v) -> 2)) + useBoth(pairUp(holder)(holder)) + useBesidePair(pairUp(beside)(given (v) -> 3)) + viaCall(n) - 8)

let kept = pairUp(holder)(holder)

let noise = churn(1000)([])

Ashes.IO.print(Ashes.Text.fromInt((given (v) -> 2)
|> pairUp(holder)
|> usePair) + " " + Ashes.Text.fromInt(useBoth(pairUp(holder)(holder)) + 2) + " " + Ashes.Text.fromInt((given (v) -> 3)
|> pairUp(beside)
|> useBesidePair) + " " + useThree(threeOf(given (v) -> 6)(holder)(given (v) -> "abc")) + " " + Ashes.Text.fromInt(viaCall(0)) + " " + Ashes.Text.fromInt(loop(0)(0)) + " " + Ashes.Text.fromInt(loop(1)(0)) + " " + Ashes.Text.fromInt(loop(2)(0)) + " " + Ashes.Text.fromInt(loop(100000)(0)) + " " + Ashes.Text.fromInt(useBoth(kept) + 2) + " " + Ashes.Text.fromInt(sumLen(noise)))
