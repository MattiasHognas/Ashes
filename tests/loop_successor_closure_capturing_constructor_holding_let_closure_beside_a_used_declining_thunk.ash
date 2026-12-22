// expect: s1B 3893 5
// A closure handed to the next iteration over a let-bound constructor cell that holds a let-bound closure,
// returned by the loop after 150,000 iterations and called after 1,000 further allocations: the closure
// stays in the arena, so the parameter keeps the arena placement and the loop returns an arena closure.
// Beside a used declining helper, which keeps the closure type out of reference-counted data.
type Box =
    | Full(Unit -> Str)
    | Empty

let recursive go (i: Int) (f: Unit -> Str) =
    if i <= 0
    then f
    else
        let h =
            given (k: Unit) -> "s" + Ashes.Text.fromInt(i)
        in
            let p = Full(h)
            in
                go(i - 1)(given (u: Unit) ->
                    match p with
                        | Full(g) -> g(u) + "B"
                        | Empty -> "none")

let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let kept =
    go(150000)(given (u: Unit) -> "z")

let recursive noise (n: Int) (acc: Int) =
    if n == 0
    then acc
    else noise(n - 1)(acc + Ashes.Text.byteLength("n" + Ashes.Text.fromInt(n)))

let total = noise(1000)(0)

Ashes.IO.print(kept(Unit) + " " + Ashes.Text.fromInt(total) + " " + Ashes.Text.fromInt(Unit
|> usedThunk
|> Ashes.Text.byteLength))
