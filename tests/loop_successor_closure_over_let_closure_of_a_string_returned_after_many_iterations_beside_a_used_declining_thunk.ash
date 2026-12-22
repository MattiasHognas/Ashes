// expect: s1?! 3893 5
// A closure handed to the next iteration over a let-bound closure that captures a let-bound string,
// returned by the loop after 150,000 iterations and called after 1,000 further allocations: the
// successor is copied onto the counted heap of its slot instead of staying in the caller's arena.
type Pair =
    | a: Int
    | b: Str

let recursive build (i: Int) acc =
    if i <= 0
    then acc
    else build(i - 1)(Ashes.Text.fromInt(i) :: acc)

let recursive joinAll acc xs =
    match xs with
        | [] -> acc
        | x :: rest -> joinAll(acc + x)(rest)

let recursive go (i: Int) (f: Unit -> Str) =
    if i <= 0
    then f
    else
        let s = "s" + Ashes.Text.fromInt(i)
        in
            let h =
                given (k: Unit) -> s + "?"
            in
                go(i - 1)(given (u: Unit) -> h(u) + "!")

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
