// expect: t2|t0|t0|s t2a|t0a|t0a|s 2abcdef|0abcdef|0abcdef|s 0a|0a|0a|s # t4|t4|t2|t2|t0|t0|s t4a|t4a|t2a|t2a|t0a|t0a|s 4abcdef|4abcdef|2abcdef|2abcdef|0abcdef|0abcdef|s 4a|4a|0a|0a|0a|0a|s
let tx i = "t" + Ashes.Text.fromInt(i) + "abcdef"

let op i =
    if i % 4 == 3
    then None
    else
        i
        |> tx
        |> Ashes.Byte.fromText
        |> Some

let show v =
    v
    |> Ashes.Byte.length
    |> Ashes.Byte.subText(v)(0)

let recursive optionView i n st acc =
    if i == n
    then st :: acc
    else
        match op(i) with
            | Some(x) ->
                optionViewNext(i + 1)(n)(2
                |> Ashes.Byte.subView(x)(0)
                |> Ashes.Byte.fromText)(st :: acc)
            | None -> optionViewNext(i + 1)(n)(st)(st :: acc)
and optionViewNext i n st acc =
    if i == n
    then st :: acc
    else optionView(i + 1)(n)(st)(st :: acc)

let recursive letView i n st acc =
    if i == n
    then st :: acc
    else
        let x =
            i
            |> tx
            |> Ashes.Byte.fromText
        in
            let q = Ashes.Byte.subView(x)(0)(3)
            in letViewNext(i + 1)(n)(q)(st :: acc)
and letViewNext i n st acc =
    if i == n
    then st :: acc
    else letView(i + 1)(n)(st)(st :: acc)

let recursive tailView i n st acc =
    if i == n
    then st :: acc
    else
        let x = tx(i)
        in
            match Ashes.Text.unconsText(x) with
                | Some((_, t)) -> tailViewNext(i + 1)(n)(t)(st :: acc)
                | None -> tailViewNext(i + 1)(n)(st)(st :: acc)
and tailViewNext i n st acc =
    if i == n
    then st :: acc
    else tailView(i + 1)(n)(st)(st :: acc)

let recursive branchView i n st acc =
    if i == n
    then st :: acc
    else
        match op(i) with
            | Some(x) ->
                branchViewNext(i + 1)(n)(if i % 4 == 0
                then Ashes.Byte.subView(x)(1)(2)
                else st)(st :: acc)
            | None -> branchViewNext(i + 1)(n)(st)(st :: acc)
and branchViewNext i n st acc =
    if i == n
    then st :: acc
    else branchView(i + 1)(n)(st)(st :: acc)

let all n =
    Ashes.Text.join("|")([]
    |> optionView(0)(n)(Ashes.Byte.fromText("s"))
    |> Ashes.Collection.List.map(show)) + " " + Ashes.Text.join("|")(letView(0)(n)("s")([])) + " " + Ashes.Text.join("|")(tailView(0)(n)("s")([])) + " " + Ashes.Text.join("|")(branchView(0)(n)("s")([]))

Ashes.IO.print(all(3) + " # " + all(6))
