// expect: lit3P. 2893
// A loop wraps its closure parameter in a counted closure handed to the next iteration and returns the
// wrapper; after one iteration the wrapped closure is the caller's own arena closure, built in the
// argument of the call: the wrapper holds a counted copy of it, run after 1,000 further allocations.
let recursive build (i: Int) acc =
    if i <= 0
    then acc
    else build(i - 1)(Ashes.Text.fromInt(i) :: acc)

let recursive joinAll acc xs =
    match xs with
        | [] -> acc
        | x :: rest -> joinAll(acc + x)(rest)

let same x = x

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

let count = noise(1000)

kept(Unit) + " " + Ashes.Text.fromInt(count) |> Ashes.IO.print
