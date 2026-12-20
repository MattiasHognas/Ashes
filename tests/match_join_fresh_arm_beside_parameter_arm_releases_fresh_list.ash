// expect: 1
type Pat =
    | PAt(Int, Pat)
    | PEmpty

let expand pattern =
    match pattern with
        | PEmpty -> [PEmpty]
        | other -> [other]

let step pattern =
    pattern
    |> expand
    |> Ashes.Collection.List.length

PEmpty
|> step
|> Ashes.IO.print
