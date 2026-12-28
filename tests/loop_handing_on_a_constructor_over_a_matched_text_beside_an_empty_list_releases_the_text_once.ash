// expect: N|t2:|t7:|q:r#N|t2:|t7:|q:r#N|t2:|t7:|q:r#N|t1:|t7:|q:r#N|t1:|t7:|q:r#N|t2:t3+t4|t7:t3+t4|q:r#500
// The pair `(s, [])` in a constructor, alone, in a list, in a pair or in an arm of a choice, and joined
// with the list of the state before it.
let tx i = "t" + Ashes.Text.fromInt(i)

let ls i = [tx(i), tx(i + 1)]

let recursive burn n acc =
    if n == 0
    then acc
    else burn(n - 1)(tx(n) :: acc)

let pair p =
    match p with
        | (s, js) -> s + ":" + Ashes.Text.join("+")(js)

let one v =
    match v with
        | Some(p) -> pair(p)
        | None -> "N"

let first v =
    match v with
        | Some(p :: _) -> pair(p)
        | _ -> "N"

let inner v =
    match v with
        | Some((p, _)) -> pair(p)
        | None -> "N"

let recursive alone i n st =
    if i == n
    then st
    else
        match ls(i) with
            | s :: _ -> alone(i + 1)(n)(Some((s, [])))
            | [] -> alone(i + 1)(n)(st)

let recursive listed i n st =
    if i == n
    then st
    else
        match ls(i) with
            | s :: _ -> listed(i + 1)(n)(Some([(s, [])]))
            | [] -> listed(i + 1)(n)(st)

let recursive nested i n st =
    if i == n
    then st
    else
        match ls(i) with
            | s :: _ -> nested(i + 1)(n)(Some(((s, []), i)))
            | [] -> nested(i + 1)(n)(st)

let recursive chosen i n st =
    if i == n
    then st
    else
        match ls(i) with
            | s :: _ ->
                chosen(i + 1)(n)(if i % 2 == 0
                then st
                else Some((s, [])))
            | [] -> chosen(i + 1)(n)(st)

let recursive chosenList i n st =
    if i == n
    then st
    else
        match ls(i) with
            | s :: _ ->
                chosenList(i + 1)(n)(if i % 2 == 0
                then st
                else Some([(s, [])]))
            | [] -> chosenList(i + 1)(n)(st)

let recursive merged i n st =
    if i == n
    then st
    else
        match if i % 3 == 0
        then None
        else Some((tx(i), ls(i))) with
            | Some((s, js)) ->
                merged(i + 1)(n)(match st with
                    | Some((_, ks)) ->
                        match js with
                            | [] -> Some((s, ks))
                            | _ -> Some((s, ["t3", "t4"]))
                    | None -> Some((s, [])))
            | None -> merged(i + 1)(n)(st)

let row show run start =
    [run(0)(0)(None), run(0)(3)(None), run(0)(8)(None), run(8)(8)(start)]
    |> Ashes.Collection.List.map(show)
    |> Ashes.Text.join("|")

let rows = [row(one)(alone)(Some(("q", ["r"]))), row(first)(listed)(Some([("q", ["r"])])), row(inner)(nested)(Some((("q", ["r"]), 9))), row(one)(chosen)(Some(("q", ["r"]))), row(first)(chosenList)(Some([("q", ["r"])])), row(one)(merged)(Some(("q", ["r"])))]

let noise =
    []
    |> burn(500)
    |> Ashes.Collection.List.length

Ashes.IO.print(Ashes.Text.join("#")(rows) + "#" + Ashes.Text.fromInt(noise))
