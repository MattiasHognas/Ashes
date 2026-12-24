// expect: N|t3/t4|t8/t9|w#N|t3|t8|w#N|t3,t3|t8,t8|w#N|k/t2+t3,m/t2+t3|k/t7+t8,m/t7+t8|w#N|So|So|w#N|t2/t3|t7/t8|w#N|t2/t3,t2/,t2/t3,t2/t3,t2/t3,t2/t3|So,So,So,So,So,So|w#N|t2/t3,t2/t3,t2/t3,t2/t3,t2/t3|So,So,So,So,So,No|w#N|So,So,So,So,So|t7,t7,t8|w#t1|N|q#500
// `Box([(s, js)])`, `Names([s])` and the like in an arm beside the old state: the parts are matched out of
// a list of the round, bound by a let of it, or read out of the state.
type Box =
    | Box(List((Str, List(Str))))
    | Names(List(Str))
    | Maybes(List(Maybe(Str)))
    | Hollow

let tx i = "t" + Ashes.Text.fromInt(i)

let ls i = [tx(i), tx(i + 1)]

let recursive burn n acc =
    if n == 0
    then acc
    else burn(n - 1)(tx(n) :: acc)

let pair p =
    match p with
        | (s, js) -> s + "/" + Ashes.Text.join("+")(js)

let some m =
    match m with
        | Some(_) -> "So"
        | None -> "No"

let show v =
    match v with
        | Box(ps) ->
            ps
            |> Ashes.Collection.List.map(pair)
            |> Ashes.Text.join(",")
        | Names(ss) -> Ashes.Text.join(",")(ss)
        | Maybes(ms) ->
            ms
            |> Ashes.Collection.List.map(some)
            |> Ashes.Text.join(",")
        | Hollow -> "N"

let recursive pairs i n st =
    if i == n
    then st
    else
        match ls(i + 1) with
            | s :: js ->
                pairs(i + 1)(n)(if i % 3 == 0
                then st
                else Box([(s, js)]))
            | [] -> pairs(i + 1)(n)(st)

let recursive heads i n st =
    if i == n
    then st
    else
        match ls(i + 1) with
            | s :: _ ->
                heads(i + 1)(n)(if i % 3 == 0
                then st
                else Names([s]))
            | [] -> heads(i + 1)(n)(st)

let recursive twice i n st =
    if i == n
    then st
    else
        let t = tx(i + 1)
        in
            twice(i + 1)(n)(if i % 3 == 0
            then st
            else Names([t, t]))

let recursive shared i n st =
    if i == n
    then st
    else
        let t = ls(i)
        in
            shared(i + 1)(n)(if i % 3 == 0
            then st
            else Box([("k", t), ("m", t)]))

let recursive wrapped i n st =
    if i == n
    then st
    else
        match ls(i) with
            | s :: _ ->
                wrapped(i + 1)(n)(if i % 3 == 0
                then st
                else Maybes([Some(s)]))
            | [] -> wrapped(i + 1)(n)(st)

let recursive kept i n st =
    if i == n
    then st
    else
        kept(i + 1)(n)(match st with
            | Box((s, js) :: _) ->
                if i % 3 == 0
                then st
                else Box([(tx(i), [tx(i + 1)])])
            | Names(_) -> st
            | _ ->
                match ls(1) with
                    | s :: js -> Box([(s, js)])
                    | [] -> st)

// Longer literals of each kind, and a choice inside the arm.
let recursive long i n st =
    if i == n
    then st
    else
        match ls(i) with
            | s :: js ->
                long(i + 1)(n)(if i % 4 == 0
                then st
                else
                    if i % 4 == 1
                    then Names([s, s, s, s, s, s])
                    else
                        if i % 4 == 2
                        then Box([(s, js), (s, []), (s, js), (s, js), (s, js), (s, js)])
                        else Maybes([Some(s), Some(s), Some(s), Some(s), Some(s), Some(s)]))
            | [] -> long(i + 1)(n)(st)

let recursive longPairs i n st =
    if i == n
    then st
    else
        match ls(i) with
            | s :: js ->
                longPairs(i + 1)(n)(match i % 3 with
                    | 0 -> st
                    | 1 -> Maybes([Some(s), Some(s), Some(s), Some(s), Some(s), None])
                    | _ -> Box([(s, js), (s, js), (s, js), (s, js), (s, js)]))
            | [] -> longPairs(i + 1)(n)(st)

let recursive longWrapped i n st =
    if i == n
    then st
    else
        match ls(i) with
            | s :: js ->
                longWrapped(i + 1)(n)(match i % 3 with
                    | 0 -> st
                    | 1 -> Names(s :: s :: js)
                    | _ -> Maybes([Some(s), Some(s), Some(s), Some(s), Some(s)]))
            | [] -> longWrapped(i + 1)(n)(st)

let once i st =
    match ls(i) with
        | s :: _ ->
            if i % 3 == 0
            then st
            else Names([s])
        | [] -> st

let row run =
    [run(0)(0)(Hollow), run(0)(3)(Hollow), run(0)(8)(Hollow), run(8)(8)(Names(["w"]))]
    |> Ashes.Collection.List.map(show)
    |> Ashes.Text.join("|")

let rows =
    [pairs, heads, twice, shared, wrapped, kept, long, longPairs, longWrapped]
    |> Ashes.Collection.List.map(row)
    |> Ashes.Text.join("#")

let single =
    [once(1)(Hollow), once(0)(Hollow), once(3)(Names(["q"]))]
    |> Ashes.Collection.List.map(show)
    |> Ashes.Text.join("|")

let noise =
    []
    |> burn(500)
    |> Ashes.Collection.List.length

Ashes.IO.print(rows + "#" + single + "#" + Ashes.Text.fromInt(noise))
