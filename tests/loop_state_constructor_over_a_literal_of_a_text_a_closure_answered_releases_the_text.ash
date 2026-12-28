// expect: 11 22,b1 | 1 11 | 27 27
// A loop's state is a constructor of a closure beside a list literal, and it stays in the arena.
// The literal holds the text the closure of the round before it answered, which is new in every
// round. The state may be handed on for any number of rounds, or returned.
let textOf (n: Int) =
    (let pad = Ashes.Text.fromInt(n)
    in
        given (u: Unit) -> pad + pad)

type Held =
    | Held(Unit -> Str, List(Str))

type Pairs =
    | Pairs(Unit -> Str, List((Int, Str)))

let recursive replaced (i: Int) (b: Held) =
    if i == 0
    then b
    else
        match b with
            | Held(f, _) ->
                [f(Unit), "b" + Ashes.Text.fromInt(i)]
                |> Held(textOf(i))
                |> replaced(i - 1)

let recursive paired (i: Int) (b: Pairs) =
    if i == 0
    then b
    else
        match b with
            | Pairs(f, _) ->
                if i % 2 == 0
                then paired(i - 1)(b)
                else
                    [(i, f(Unit))]
                    |> Pairs(f)
                    |> paired(i - 1)

let recursive sized (i: Int) (b: Held) (size: Int) =
    if i == 0
    then size
    else
        match b with
            | Held(f, xs) ->
                sized(i - 1)(Held(textOf(i))([f(Unit)]))(size + Ashes.Text.byteLength(Ashes.Text.join("")(xs)))

let shownReplaced (n: Int) =
    match []
    |> Held(given (u) -> "x")
    |> replaced(n) with
        | Held(f, xs) -> f(Unit) + " " + Ashes.Text.join(",")(xs)

let shownPaired (n: Int) =
    match []
    |> Pairs(textOf(1))
    |> paired(n) with
        | Pairs(f, (i, s) :: _) -> Ashes.Text.fromInt(i) + " " + s
        | Pairs(f, []) -> f(Unit)

let size (n: Int) =
    0
    |> sized(n)(Held(given (u) -> "x")([]))
    |> Ashes.Text.fromInt

Ashes.IO.print(shownReplaced(4) + " | " + shownPaired(5) + " | " + size(12) + " " + size(12))
