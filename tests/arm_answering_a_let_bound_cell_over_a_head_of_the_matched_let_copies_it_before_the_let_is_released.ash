// expect: St2NSqSt5|St2/2;N|St1t2;St3t4|6|St3
type Hold =
    | Fn(Str, Unit -> Str)
    | Plain(Str)

let tx i = "t" + Ashes.Text.fromInt(i)

let ls i =
    if i % 5 == 4
    then []
    else [tx(i), tx(i + 1)]

let show v =
    match v with
        | Some(s) -> "S" + s
        | None -> "N"

let step i (st: Maybe(Str)) =
    (let w = ls(i)
    in
        match w with
            | s :: _ ->
                let a = Some(s)
                in a
            | [] -> st)

let recursive loop i n st =
    if i == n
    then st
    else
        st
        |> step(i)
        |> loop(i + 1)(n)

let pick i flag =
    (let w = ls(i)
    in
        match w with
            | s :: _ ->
                let a = Some((s, i))
                in
                    if flag
                    then a
                    else None
            | [] -> None)

let showPair v =
    match v with
        | Some((s, k)) -> "S" + s + "/" + Ashes.Text.fromInt(k)
        | None -> "N"

let both i =
    (let w = ls(i)
    in
        match w with
            | s :: t :: _ ->
                let a = Some(s + t)
                in
                    let b = [a]
                    in b
            | _ -> [])

let held i =
    (let w = ls(i)
    in
        match w with
            | s :: _ ->
                let a = Plain(s)
                in a
            | [] -> Plain("e"))

let size v =
    match v with
        | Plain(s) -> Ashes.Text.byteLength(s)
        | Fn(s, _) -> Ashes.Text.byteLength(s)

let recursive inline i n st =
    if i == n
    then st
    else
        let w = ls(i)
        in
            loop(n)(n)(match w with
                | s :: _ ->
                    let a = Some(s)
                    in a
                | [] -> st)

let recursive sizes i n acc =
    if i == n
    then acc
    else
        sizes(i + 1)(n)(acc + size(held(i)))

Ashes.IO.print(show(step(2)(None)) + show(step(4)(None)) + show(step(4)(Some("q"))) + show(loop(0)(6)(None)) + "|" + showPair(pick(2)(true)) + ";" + showPair(pick(2)(false)) + "|" + Ashes.Text.join(";")(3
|> both
|> Ashes.Collection.List.append(both(1))
|> Ashes.Collection.List.map(show)) + "|" + Ashes.Text.fromInt(sizes(0)(3)(0)) + "|" + show(inline(3)(5)(None)))
