// expect: 123a?a!a?2893
// A curried stage returned by one local function and again by a second that calls it, then put in
// a list: the stage's label is held by data, so Str -> Str is declined.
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

let gs =
    (let inner =
        given (n: Int) ->
            n
            |> fresh
            |> k2
    in
        let outer =
            given (n: Int) -> inner(n + 1)
        in [outer(2), suffix("?")])

let count = noise(1000)

Ashes.IO.print(runAll("a")(gs) + runAll("a")(base) + Ashes.Text.fromInt(count))
