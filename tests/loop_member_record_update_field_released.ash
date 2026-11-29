// expect: 5
type Sup =
    | next: Int
    | notes: List(Str)

type Res =
    | ty: Int
    | supply: Sup
    | error: Maybe(Str)

let infer (name: Str) (supply: Sup) =
    (let noted = supply with notes = name :: supply.notes
    in Res(ty = Ashes.Text.length(name), supply = noted, error = None))

let recursive pass members (supply: Sup) summaries =
    match members with
        | [] -> (supply, summaries)
        | name :: rest ->
            let memberSupply = supply with next = 2
            in
                match infer(name)(memberSupply) with
                    | Res { error = Some(_) } -> (supply, [])
                    | Res { ty = ty, supply = noted, error = None } -> pass(rest)(noted)(ty :: summaries)

let recursive notesLength (notes: List(Str)) =
    match notes with
        | [] -> 0
        | n :: rest -> Ashes.Text.length(n) + notesLength(rest)

match pass(["a"])(Sup(next = 1, notes = ["seed"]))([]) with
    | (noted, _) ->
        noted.notes
        |> notesLength
        |> Ashes.IO.print
