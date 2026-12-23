// expect: 123451234591234512345612345123453123456123458;123457;1234512345612345123453123452893used!
// A top-level counted closure is captured by the curried stages of a function called several times, by
// partial applications kept in a list, and by a loop; it is still called after all of them.
// Beside a used declining thunk.
let recursive build (i: Int) acc =
    if i <= 0
    then acc
    else build(i - 1)(Ashes.Text.fromInt(i) :: acc)

let recursive joinAll acc xs =
    match xs with
        | [] -> acc
        | x :: rest -> joinAll(acc + x)(rest)

let noise (k: Int) =
    []
    |> build(k)
    |> joinAll("")
    |> Ashes.Text.length

let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let mkc (n: Int) =
    (let xs = build(n)([])
    in
        given (u: Unit) -> joinAll("")(xs))

let p0 = mkc(5)

let useTwo (a: Int) (b: Int) (c: Int) = p0(Unit) + Ashes.Text.fromInt(a + b + c)

let part = useTwo(1)

let part2 = part(2)

let recursive again (i: Int) (acc: Str) =
    if i == 0
    then acc
    else again(i - 1)(acc + p0(Unit) + useTwo(i)(i)(i))

let kept = [useTwo(3)(4), part(5)]

let recursive callAll acc fs =
    match fs with
        | [] -> acc
        | f :: rest -> callAll(acc + f(1) + ";")(rest)

let z = noise(1000)

Ashes.IO.print(again(3)("") + part2(3) + callAll("")(kept) + again(2)("") + p0(Unit) + Ashes.Text.fromInt(z) + usedThunk(0))
