// expect: 10 4
// A top-level list of constrained functions generalized over Add, read as a scrutinee at Int
let double x = x + x

let fs = [double, double]

let recursive noise (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else noise(n - 1)(Ashes.Text.fromInt(n) + "zzzzzzzzzzzzzzzz" :: acc)

let spent = noise(1000)([])

let second =
    match fs with
        | _ :: g :: _ ->
            2
            |> g
            |> Ashes.Text.fromInt
        | _ -> "none"

Ashes.IO.print(
    match fs with
        | f :: _ ->
            Ashes.Text.fromInt(f(5)) + " " + second
        | [] -> "none"
)
