// The loop's next accumulator is a list matched out of a fresh aggregate holding a call's result;
// each iteration's accumulator is released.
// expect: x1
type Box =
    | Box(Str, List(Str))
    | NoBox

let recursive build n acc =
    if n == 0
    then acc
    else build(n - 1)("x" + Ashes.Text.fromInt(n) :: acc)

let recursive join xs acc =
    match xs with
        | [] -> acc
        | x :: rest -> join(rest)(acc + x)

let recursive loop i acc =
    if i == 0
    then join(acc)("")
    else
        let box =
            []
            |> build(i)
            |> Box("b" + Ashes.Text.fromInt(i))
        in
            match box with
                | Box(name, more) -> loop(i - 1)(more)
                | NoBox -> ""

[]
|> loop(5)
|> Ashes.IO.print
