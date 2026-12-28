// expect: 123123a!a?2893
// A curried stage called once and then put in a list: one use other than a call keeps its label in
// the closure data gate, so Str -> Str is declined.
let k2 a b = a

let suffix (s: Str) =
    given (t: Str) -> t + s

let recursive runAll (x: Str) fs =
    match fs with
        | [] -> ""
        | f :: rest -> f(x) + runAll(x)(rest)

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

let fresh (n: Int) =
    []
    |> build(n)
    |> joinAll("")

let base = [suffix("!"), suffix("?")]

let p =
    3
    |> fresh
    |> k2

let first = p(1)

let gs = [p]

let count = noise(1000)

Ashes.IO.print(first + runAll("a")(gs) + runAll("a")(base) + Ashes.Text.fromInt(count))
