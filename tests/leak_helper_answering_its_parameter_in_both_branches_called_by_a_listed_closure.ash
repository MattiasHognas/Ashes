// expect: 600
// A helper answers its text parameter from both branches of an `if`, and a closure in a list calls
// it with a captured text. The closure asks for the answer in the arena, so the helper copies the
// parameter it owns there and releases it, over 200 walks.
let tx i = "t" + Ashes.Text.fromInt(i)

let recursive gwalk1 fs acc =
    match fs with
        | [] -> acc
        | f :: rest -> gwalk1(rest)(f(1) :: acc)

let step1 i (st: Str) =
    if i % 2 == 0
    then st
    else st

let walk1 n =
    (let st = tx(n + 40)
    in
        let fs =
            [given (x) -> step1(n + x)(st)]
        in gwalk1(fs)([]))

let recursive len xs a =
    match xs with
        | [] -> a
        | x :: r -> len(r)(a + Ashes.Text.byteLength(x))

let recursive rounds1 i acc =
    if i == 200
    then acc
    else
        rounds1(i + 1)(acc + len(walk1(i % 7))(0))

0
|> rounds1(0)
|> Ashes.Text.fromInt
|> Ashes.IO.print
