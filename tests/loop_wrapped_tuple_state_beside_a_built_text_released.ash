// expect: o:t1,t2|o:|t1:o,o,o,t1,t2|t0:o,o|o:t6,t7|o:
// A loop's optional pair is rebuilt over the matched list in one arm and out of a new text in the
// other: the new text stays in the arena, and the list the first arm kept is given back each round.
let tx i = "t" + Ashes.Text.fromInt(i)

let mk i =
    if i % 4 == 0
    then None
    else Some((tx(i), [tx(i), tx(i + 1)]))

let show v =
    match v with
        | Some((s, js)) -> s + ":" + Ashes.Text.join(",")(js)
        | None -> "N"

let recursive literal j m a =
    if j >= m
    then a
    else
        literal(j + 1)(m)(match a with
            | Some((_, js)) -> Some(("o", js))
            | None -> Some(("z", [])))

let recursive built j m a =
    if j >= m
    then a
    else
        built(j + 1)(m)(match a with
            | Some((s, js)) -> Some((s, "o" :: js))
            | None -> Some((tx(j), [])))

let recursive outer i n st =
    if i == n
    then st
    else
        i
        |> mk
        |> literal(0)(2)
        |> outer(i + 1)(n)

let shown =
    [1
    |> mk
    |> literal(0)(3), 4
    |> mk
    |> literal(0)(3), 1
    |> mk
    |> built(0)(3), 4
    |> mk
    |> built(0)(3), 1
    |> mk
    |> outer(0)(7), 1
    |> mk
    |> outer(0)(9)]

shown
|> Ashes.Collection.List.map(show)
|> Ashes.Text.join("|")
|> Ashes.IO.print
