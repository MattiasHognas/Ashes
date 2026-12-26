// expect: t900,u|t0,u|t1,u t1,u t1,u t1,u t0,u t1 t3,u # t900,u|t0,u|t1,u|t2,u|t3,u|t3,u t3,u t3,u t4,u t3,u t4 t6,u
let tx i = "t" + Ashes.Text.fromInt(i) + ",u"

let ls i =
    if i % 5 == 4
    then []
    else [tx(i), tx(i + 1)]

let op i =
    if i % 4 == 3
    then None
    else
        i
        |> tx
        |> Some

let show v =
    v
    |> Ashes.Byte.length
    |> Ashes.Byte.subText(v)(0)

let headOf i (st: Bytes) =
    match ls(i) with
        | s :: _ -> Ashes.Byte.fromText(s)
        | [] -> st

let namedHeadOf i (st: Bytes) =
    match ls(i) with
        | s :: _ ->
            let b = Ashes.Byte.fromText(s)
            in b
        | [] -> st

let optionOf i (st: Bytes) =
    match op(i) with
        | Some(s) -> Ashes.Byte.fromText(s)
        | None -> st

let branchOf i (st: Bytes) =
    match (tx(i), i) with
        | (s, k) ->
            if k % 3 == 1
            then st
            else Ashes.Byte.fromText(s)

let splitOf i (st: Bytes) =
    match Ashes.Text.split(tx(i))(",") with
        | a :: _ -> Ashes.Byte.fromText(a)
        | [] -> st

let recursive traced i n st =
    if i == n
    then show(st)
    else
        let a =
            let w = ls(i)
            in
                match w with
                    | s :: _ -> Ashes.Byte.fromText(s)
                    | [] -> st
        in show(st) + "|" + traced(i + 1)(n)(a)

let recursive stepped step i n st =
    if i == n
    then show(st)
    else
        st
        |> step(i)
        |> stepped(step)(i + 1)(n)

let recursive walked fs last =
    match fs with
        | [] -> last
        | f :: rest ->
            1
            |> f
            |> walked(rest)

let folded n =
    (let st =
        40
        |> tx
        |> Ashes.Byte.fromText
        |> headOf(n)
    in
        41
        |> tx
        |> Ashes.Byte.fromText
        |> walked([given (x) -> st, given (x) -> headOf(n + x)(st)])
        |> show)

let start =
    900
    |> tx
    |> Ashes.Byte.fromText

let all n = [traced(0)(n)(start), stepped(headOf)(0)(n)(start), stepped(namedHeadOf)(0)(n)(start), stepped(optionOf)(0)(n)(start), stepped(branchOf)(0)(n)(start), stepped(splitOf)(0)(n)(start), folded(n)]

Ashes.IO.print(Ashes.Text.join(" ")(all(2)) + " # " + Ashes.Text.join(" ")(all(5)))
