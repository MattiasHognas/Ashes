// expect: 123a?a!a?2893
// A recursive local closure returns a curried stage after recursing; the stage is put in a list, so
// its label is held by data and Str -> Str is declined.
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
    (let recursive pick =
        given (i: Int) ->
            if i <= 0
            then
                3
                |> fresh
                |> k2
            else pick(i - 1)
    in [pick(3), suffix("?")])

let count = noise(1000)

Ashes.IO.print(runAll("a")(gs) + runAll("a")(base) + Ashes.Text.fromInt(count))
