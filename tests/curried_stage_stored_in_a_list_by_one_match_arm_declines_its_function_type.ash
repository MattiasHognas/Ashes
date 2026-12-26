// expect: 123a!a!a?2893
// A curried stage over a fresh string is put in a list by one match arm: its generic label is held
// by data, so Str -> Str is declined; the list is read after 1,000 further allocations.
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

let count = noise(10)

let gs =
    match count with
        | 0 -> [suffix(".")]
        | _ -> [p, suffix("!")]

let more = noise(1000)

Ashes.IO.print(runAll("a")(gs) + runAll("a")(base) + Ashes.Text.fromInt(more))
