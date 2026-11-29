// A loop builds a let-bound record update of its parameter for a helper call, then rebuilds the
// parameter from the helper's result: the arena record's retain of the unchanged field is released
// at the back edge, so no earlier note list is kept.
// expect: 300
type Note =
    | TypeNote(Int, Str)

type Supply =
    | nextId: Int
    | notes: List(Note)
    | sites: List(Int)
    | flows: List(Int)

let withNote (note: Note) (supply: Supply) = supply with notes = note :: supply.notes

let recursive pass (members: List(Int)) (supply: Supply) (count: Int) =
    match members with
        | [] -> (supply, count)
        | member :: rest ->
            let memberSupply = supply with sites = [], flows = []
            in
                let noted =
                    withNote(TypeNote(member)("t" + Ashes.Text.fromInt(member)))(memberSupply)
                in pass(rest)((supply with notes = noted.notes))(count + member)

let notesOf (supply: Supply) = Ashes.Collection.List.length(supply.notes)

let recursive run (n: Int) (total: Int) =
    match n with
        | 0 -> total
        | _ ->
            match pass([1, 2, n])(Supply(nextId = 0, notes = [], sites = [], flows = []))(0) with
                | (noted, _count) -> run(n - 1)(total + notesOf(noted))

0
|> run(100)
|> Ashes.Text.fromInt
|> Ashes.IO.print
