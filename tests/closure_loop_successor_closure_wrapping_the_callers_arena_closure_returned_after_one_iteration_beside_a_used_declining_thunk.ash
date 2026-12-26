// expect: lit3P. 2893
// A loop wraps its closure parameter in a closure handed to the next iteration and returns the
// wrapper; after one iteration the wrapped closure is the caller's own arena closure, built in the
// argument of the call. Beside a used declining thunk the function type has no complete counted
// copy, so the wrapper stays in the arena with the closure it holds, run after 1,000 further
// allocations.
let recursive build (i: Int) acc =
    if i <= 0
    then acc
    else build(i - 1)(Ashes.Text.fromInt(i) :: acc)

let recursive joinAll acc xs =
    match xs with
        | [] -> acc
        | x :: rest -> joinAll(acc + x)(rest)

let same x = x

let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let noise (k: Int) =
    []
    |> build(k)
    |> joinAll("")
    |> Ashes.Text.length

let mk (n: Int) =
    (let xs = build(n)([])
    in
        given (u: Unit) -> joinAll("")(xs))

let recursive s1 (i: Int) (a: Unit -> Str) (b: Unit -> Str) =
    if i <= 0
    then b
    else
        let next =
            i % 5 + 1
            |> mk
            |> same
        in
            s1(i - 1)(next)(given (u: Unit) -> a(u) + ".")

let lit =
    "lit" + Ashes.Text.fromInt(noise(3))

let kept =
    s1(1)(given (u: Unit) -> lit + "P")(given (u: Unit) -> "q")

let count =
    noise(Ashes.Text.byteLength(usedThunk(0)) + 995)

kept(Unit) + " " + Ashes.Text.fromInt(count) |> Ashes.IO.print
