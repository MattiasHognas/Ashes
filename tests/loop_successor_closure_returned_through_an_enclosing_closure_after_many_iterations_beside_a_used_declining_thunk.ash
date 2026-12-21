// expect: s1!# 3893 5
// A loop's successor closure over a let-bound closure of an Int is returned after 150,000 iterations
// inside a function that wraps it in a closure of its own; the wrapper is called after 1,000 further
// allocations, so the loop's closure must not live in the arena its caller reclaims.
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
        let h =
            given (k: Unit) -> "s" + Ashes.Text.fromInt(i)
        in
            go(i - 1)(given (u: Unit) -> h(u) + "!")

let outer (n: Int) =
    (let g =
        go(n)(given (u: Unit) -> "z")
    in
        given (u: Unit) -> g(u) + "#")

let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let kept = outer(150000)

let recursive noise (n: Int) (acc: Int) =
    if n == 0
    then acc
    else noise(n - 1)(acc + Ashes.Text.byteLength("n" + Ashes.Text.fromInt(n)))

let total = noise(1000)(0)

Ashes.IO.print(kept(Unit) + " " + Ashes.Text.fromInt(total) + " " + Ashes.Text.fromInt(Unit
|> usedThunk
|> Ashes.Text.byteLength))
