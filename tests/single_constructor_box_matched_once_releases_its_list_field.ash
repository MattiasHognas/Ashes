// A let-bound value of a single-constructor type, built from a fresh string and a fresh list and
// destructured once by a single-arm match inside a function, releases both fields when the
// function returns normally.
// expect: 13|1005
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
        match box with
            | Box(name, more) -> Ashes.Text.byteLength(name) + len(more)(0))

Ashes.IO.print(Ashes.Text.fromInt(work(10)) + "|" + Ashes.Text.fromInt(work(1000)))
