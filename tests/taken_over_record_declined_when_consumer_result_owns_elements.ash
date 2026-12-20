// expect: 0
type Pat =
    | PAt(Int, Pat)
    | PEmpty
    | PVar(Str)

let expand pattern =
    match pattern with
        | PEmpty -> [PEmpty]
        | other -> [other]

let first patterns acc =
    match patterns with
        | [] -> []
        | pattern :: rest -> [pattern]

let recursive loop cases acc =
    match cases with
        | [] -> []
        | (p, b) :: rest ->
            acc
            |> first(expand(p))
            |> loop(rest)

[]
|> loop([(PEmpty, 3)])
|> Ashes.Collection.List.length
|> Ashes.IO.print
