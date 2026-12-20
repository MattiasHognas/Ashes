// A single-constructor value holding two fresh lists, built in the match scrutinee and destructured
// by its only arm, releases both lists.
// expect: 30
type Pair =
    | Pair(List(Str), List(Str))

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
    match []
    |> build(n + n)
    |> Pair(build(n)([])) with
        | Pair(left, right) -> len(left)(0) + len(right)(0)

10
|> work
|> Ashes.IO.print
