// expect: 2
type Con =
    | name: Str
    | args: List(Int)

let keep (constraints: List(Con)) = constraints

let recursive zip (requirements: List(Con)) fallback =
    match requirements with
        | [] -> []
        | requirement :: rest -> (requirement, fallback) :: zip(rest)(fallback)

let recursive resolved demands =
    match demands with
        | [] -> []
        | (constraint, stage) :: rest ->
            let reduced = keep([constraint])
            in zip(reduced)(stage) :: resolved(rest)

let demands = [(Con(name = "Show" + "", args = [1]), 1), (Con(name = "Eq" + "", args = [2]), 2)]

demands
|> resolved
|> Ashes.Collection.List.length
|> Ashes.IO.print
