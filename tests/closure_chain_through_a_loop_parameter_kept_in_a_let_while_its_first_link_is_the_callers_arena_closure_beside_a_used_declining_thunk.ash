// expect: used! 1 lit3p12312 1250025002 1lit3p 2893
// A loop rebuilds its closure parameter as a closure calling the previous one: each link takes a
// reference to its predecessor, and the first link, the caller's arena closure, is copied. The
// chains are kept in lets and run after 1,000 further allocations; one is never run.
// Each link that is run calls the one before it on the program's own stack, so the chain that is run is
// shorter than the one that only is released.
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

let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let recursive s2 (i: Int) (acc: Unit -> Str) =
    if i <= 0
    then acc
    else
        let next =
            i % 3 + 1
            |> mk
            |> same
        in
            s2(i - 1)(given (u: Unit) -> acc(u) + next(u))

let recursive s2i (i: Int) (f: Int -> Int) =
    if i <= 0
    then f
    else
        s2i(i - 1)(given (x: Int) -> f(x) + i)

let lit =
    "lit" + Ashes.Text.fromInt(noise(3))

let first =
    1
    |> mk
    |> same

let plain =
    given (u: Unit) -> lit + "p"

let none = s2(0)(first)

let two = s2(2)(plain)

let unread = s2(200000)(first)

let sum =
    s2i(50000)(given (x: Int) -> x + 1)

let count = noise(1000)

usedThunk(Unit) + " " + none(Unit) + " " + two(Unit) + " " + Ashes.Text.fromInt(sum(1)) + " " + first(Unit) + plain(Unit) + " " + Ashes.Text.fromInt(count) |> Ashes.IO.print
