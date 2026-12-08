// expect: 10
// A local list of constrained functions generalized over Add, read as a scrutinee at Int inside a function
let double x = x + x

let run unit =
    (let fs = [double]
    in
        match fs with
            | f :: _ ->
                5
                |> f
                |> Ashes.Text.fromInt
            | [] -> "none")

Unit
|> run
|> Ashes.IO.print
