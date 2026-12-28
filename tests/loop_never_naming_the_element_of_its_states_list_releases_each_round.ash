// expect: t900: # t3: # t32 # b1 # 6561
let tx i = "t" + Ashes.Text.fromInt(i)

let mk i = (tx(i), [tx(i), tx(i + 1)])

let show v =
    match v with
        | (s, js) -> s + ":" + Ashes.Text.join(",")(js)

let recursive shown i n st =
    if i == n
    then
        show(match st with
            | (s, _) -> (s, []))
    else
        shown(i + 1)(n)(let x = mk(i)
        in
            match x with
                | (s, _) -> (s, []))

let recursive answered i n st =
    if i == n
    then
        let w =
            (match st with
                | (s, _) -> (s, []), i)
        in
            match w with
                | (a, _) -> a
    else
        answered(i + 1)(n)(match i % 3 with
            | 0 ->
                let x = mk(i)
                in
                    match x with
                        | (s, _) -> (s, [])
            | _ -> st)

type Kept(a) =
    | Kept(Str, List(a))

let recursive named i n st =
    if i == n
    then
        match st with
            | Kept(s, js) ->
                s + Ashes.Text.fromInt(Ashes.Collection.List.length(js))
    else
        named(i + 1)(n)(match st with
            | Kept(_, js) ->
                Kept(tx(i))(js))

let recursive rounds i total =
    if i == 0
    then total
    else
        rounds(i - 1)(total + Ashes.Text.byteLength(shown(0)(i % 7)(mk(i)) + show(i
        |> mk
        |> answered(0)(i % 7)) + named(0)(i % 7)(Kept(tx(i))([tx(i)])) + named(0)(i % 5)(Kept(tx(i))([i, i]))))

Ashes.IO.print(shown(0)(0)(mk(900)) + " # " + show(900
|> mk
|> answered(0)(5)) + " # " + named(0)(4)(Kept("a")([1, 2])) + " # " + named(0)(0)(Kept("b")(["x"])) + " # " + Ashes.Text.fromInt(rounds(500)(0)))
