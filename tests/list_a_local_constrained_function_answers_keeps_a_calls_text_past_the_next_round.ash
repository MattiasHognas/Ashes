// expect: a17 b17 c17 1 a12 b12 c12 1 a11 1 1
// A local function with a trait requirement (`k == key`) stores the text a call returned into the
// list it answers, and a loop hands that list on. The text of each round stays in the list for the
// rounds after it. Every local function reads a text of the function around it.
type Case =
    | tag: Int
    | label: Str

let program (n: Int) =
    (let pad = Ashes.Text.fromInt(n)
    in
        let recursive put key value entries =
            match entries with
                | [] -> [(key, value)]
                | (k, v) :: tail ->
                    if k == key && Ashes.Text.byteLength(pad) > 0
                    then (key, value) :: tail
                    else (k, v) :: put(key)(value)(tail)
        in
            let labelOf (c: Case) = c.label
            in
                let suffixed (c: Case) = c.label + pad
                in
                    let recursive record cases facts saved =
                        match cases with
                            | [] -> saved
                            | c :: tail ->
                                saved
                                |> put(labelOf(c))(facts)
                                |> record(tail)(facts)
                    in
                        let recursive counted cases saved =
                            match cases with
                                | [] -> saved
                                | c :: tail ->
                                    saved
                                    |> put(suffixed(c))(c.tag)
                                    |> counted(tail)
                        in
                            let recursive shown saved =
                                match saved with
                                    | [] -> pad
                                    | (k, v) :: rest -> k + Ashes.Text.fromInt(v) + " " + shown(rest)
                            in
                                let cases = [Case(tag = 1, label = "a" + pad), Case(tag = 2, label = "b" + pad), Case(tag = 2, label = "c" + pad)]
                                in
                                    let both = record(cases)(7)([])
                                    in
                                        let twice = counted(Case(tag = 9, label = "a") :: Case(tag = 9, label = "b") :: Case(tag = 9, label = "c") :: [Case(tag = 2, label = "a"), Case(tag = 2, label = "b"), Case(tag = 2, label = "c")])([])
                                        in
                                            shown(both) + " " + shown(twice) + " " + shown(counted([Case(tag = 1, label = "a")])([])) + " " + shown([]))

1
|> program
|> Ashes.IO.print
