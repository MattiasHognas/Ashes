// expect: 321 3893 5
// A closure handed to the next iteration over a let-bound tuple that holds the previous closure, for
// 150,000 iterations, called after 1,000 further allocations: the loop takes a reference of its own to the
// caller's closure at entry, since the first tuple stores it as a counted value.
// Beside a used declining helper, which keeps the closure type out of reference-counted data.

let recursive go (i: Int) (f: Unit -> Str) =
    if i <= 0
    then f
    else
        let h =
            given (k: Unit) -> "s" + Ashes.Text.fromInt(i)
        in
            let p = (f, i)
            in
                go(i - 1)(given (u: Unit) ->
                    match p with
                        | (g, n) ->
                            (if n > 2
                            then ""
                            else g(u)) + Ashes.Text.fromInt(n))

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
