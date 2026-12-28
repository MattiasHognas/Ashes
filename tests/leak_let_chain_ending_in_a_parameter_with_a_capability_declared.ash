// expect: 600
// A helper answers its text parameter at the end of a let chain bound to a name (`let a = (let x =
// "lit" in st) in a`) in a program that declares a capability: the chain's scope copies the
// parameter out, behind the check for a pending post, and the name owns that copy and hands it
// over as the answer, over 200 walks.
capability Hop =
    | hop : Int -> Str

let tx i = "t" + Ashes.Text.fromInt(i)

let recursive gwalk fs acc =
    match fs with
        | [] -> acc
        | f :: rest -> gwalk(rest)(f(1) :: acc)

let step i (st: Str) =
    (let a =
        let x = "lit"
        in st
    in a)

let walk n =
    (let st = tx(n + 40)
    in
        let fs =
            [given (x) -> step(n + x)(st)]
        in gwalk(fs)([]))

let recursive len xs a =
    match xs with
        | [] -> a
        | x :: r -> len(r)(a + Ashes.Text.byteLength(x))

let recursive rounds i acc =
    if i == 200
    then acc
    else
        rounds(i + 1)(acc + len(walk(i % 7))(0))

0
|> rounds(0)
|> Ashes.Text.fromInt
|> Ashes.IO.print
