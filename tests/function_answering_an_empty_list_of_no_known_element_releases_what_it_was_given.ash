// expect: 900t900: # 3t2odd # t5!:t6 # 1t1:|1t1: # 16314
let tx i = "t" + Ashes.Text.fromInt(i)

let mk i = (i, tx(i), [tx(i + 1)])

let show v =
    match v with
        | (k, s, js) -> Ashes.Text.fromInt(k) + s + ":" + Ashes.Text.join(",")(js)

let count v =
    match v with
        | (k, s, js) -> Ashes.Text.fromInt(k + Ashes.Collection.List.length(js)) + s

let recursive loop i n st =
    if i == n
    then st
    else
        loop(i + 1)(n)(if i % 5 == 3
        then st
        else mk(i))

let bare i st =
    (let w =
        (match st with
            | (k, s, _) -> (k, s, []), i)
    in
        match w with
            | (a, _) -> a)

let walk n =
    900
    |> mk
    |> loop(0)(n)
    |> bare(n)

let numbered i =
    match walk(i) with
        | (k, s, js) -> (k, s, i :: js)

let texted i =
    match walk(i) with
        | (k, s, js) -> s + "!:" + Ashes.Text.join(",")(tx(k + 1) :: js)

let only i =
    if i % 2 == 0
    then
        i
        |> tx
        |> Ok
    else Error("odd")

let turned i =
    match only(i) with
        | Ok(s) -> Error(s + "!")
        | Error(e) -> Error(e)

let asText i =
    match turned(i) with
        | Ok(s) -> s
        | Error(e) -> e

let asNumber i =
    match turned(i) with
        | Ok(n) -> Ashes.Text.fromInt(n + 1)
        | Error(e) -> e

let recursive applied fs acc =
    match fs with
        | [] -> acc
        | f :: rest -> applied(rest)(f(1) :: acc)

let given2 n =
    (let st = walk(n)
    in
        let fs =
            [given (x) -> st, given (x) -> bare(x)(st)]
        in applied(fs)([]))

let recursive rounds i total =
    if i == 0
    then total
    else
        rounds(i - 1)(total + Ashes.Text.byteLength(show(walk(i % 7)) + count(numbered(i % 7)) + texted(i % 7) + asText(i) + asNumber(i) + Ashes.Text.join("|")(i % 7
        |> given2
        |> Ashes.Collection.List.map(show))))

Ashes.IO.print(show(walk(0)) + " # " + count(numbered(3)) + asText(1) + " # " + texted(6) + " # " + Ashes.Text.join("|")(2
|> given2
|> Ashes.Collection.List.map(show)) + " # " + Ashes.Text.fromInt(rounds(500)(0)))
