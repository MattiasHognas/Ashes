// expect: 123a!a?2893
// A curried stage kept in a let and called inside an async block after an await: a coroutine use
// keeps the stage's label in the closure data gate.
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

let task =
    async(let n = await async 5
    in p(n))

let count = noise(1000)

Ashes.IO.print((match Ashes.Task.run(task) with
    | Ok(s) -> s
    | Error(_) -> "err") + runAll("a")(base) + Ashes.Text.fromInt(count))
