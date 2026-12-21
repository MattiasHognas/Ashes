// A let-bound single-constructor value matched twice keeps its fields for the second match and
// releases them once, after both.
// expect: 23
type Box =
    | Box(Str, List(Str))

let recursive build n acc =
    if n == 0
    then acc
    else build(n - 1)("x" + Ashes.Text.fromInt(n) :: acc)

let recursive len xs acc =
    match xs with
        | [] -> acc
        | _ :: rest -> len(rest)(acc + 1)

let recursive join xs acc =
    match xs with
        | [] -> acc
        | x :: rest -> join(rest)(acc + x)

let recursive noise n acc =
    if n == 0
    then acc
    else noise(n - 1)(acc + Ashes.Text.byteLength("n" + Ashes.Text.fromInt(n)))

let work (n: Int) =
    (let box =
        []
        |> build(n)
        |> Box("b" + Ashes.Text.fromInt(n))
    in
        let first =
            match box with
                | Box(name, _) -> Ashes.Text.byteLength(name)
        in
            match box with
                | Box(name, more) -> first + Ashes.Text.byteLength(name) + len(more)(0) + len(more)(0) - 3)

10
|> work
|> Ashes.IO.print
