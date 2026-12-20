// A single-constructor value nesting another single-constructor value, each holding a fresh list,
// destructured by one nested pattern, releases every list.
// expect: 25|x1x2x3
type Inner =
    | Inner(List(Str))

type Outer =
    | Outer(Inner, List(Str))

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
    (let outer =
        []
        |> build(n + 5)
        |> Outer([]
        |> build(n)
        |> Inner)
    in
        match outer with
            | Outer(Inner(first), second) ->
                Ashes.Text.fromInt(len(first)(0) + len(second)(0)) + "|" + join(build(3)([]))(""))

10
|> work
|> Ashes.IO.print
