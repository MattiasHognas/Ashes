// expect: Show1Eq2
type Con =
    | name: Str
    | args: List(Int)

let recursive append xs ys =
    match xs with
        | [] -> ys
        | x :: r -> x :: append(r)(ys)

let recursive zip (requirements: List(Con)) fallback =
    match requirements with
        | [] -> []
        | requirement :: rest -> (requirement, fallback) :: zip(rest)(fallback)

let recursive resolved demands =
    match demands with
        | [] -> []
        | (constraint, stage) :: rest ->
            rest
            |> resolved
            |> append(zip([constraint])(stage))

let demands = [(Con(name = "Show" + "", args = [1]), 1), (Con(name = "Eq" + "", args = [2]), 2)]

let recursive describe pairs =
    match pairs with
        | [] -> ""
        | (con, stage) :: rest -> con.name + Ashes.Text.fromInt(stage) + describe(rest)

demands
|> resolved
|> describe
|> Ashes.IO.print
