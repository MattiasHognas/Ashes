// expect: 123123a!a?2893
// A curried stage over a fresh string, kept in a let and called in two match arms, is only ever
// called: its generic label is left out of the closure data gate, so Str -> Str closures in a list
// are counted data, read after 1,000 further allocations.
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

let count = noise(1000)

let r =
    match count with
        | 0 -> p(1)
        | _ -> p(2) + p(3)

Ashes.IO.print(r + runAll("a")(base) + Ashes.Text.fromInt(count))
