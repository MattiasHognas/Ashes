// expect: t4: t3: t2b: t7: 2102
// The list of the answer is always empty, and what it would hold is said only where the answer is read.
let tx i = "t" + Ashes.Text.fromInt(i)

let mk i = (tx(i), [tx(i), tx(i + 1)])

let show v =
    match v with
        | (s, js) -> s + ":" + Ashes.Text.join(",")(js)

let recursive every i n st =
    if i == n
    then
        match st with
            | (s, _) -> (s, [])
    else
        every(i + 1)(n)(let x = mk(i)
        in
            match x with
                | (s, _) -> (s, []))

let recursive some i n st =
    if i == n
    then
        match st with
            | (s, _) -> (s, [])
    else
        some(i + 1)(n)(match i % 3 with
            | 0 ->
                let x = mk(i)
                in
                    match x with
                        | (s, _) -> (s, [])
            | _ -> st)

let recursive bound i n st =
    if i == n
    then
        let w =
            (match st with
                | (s, _) -> (s, []), i)
        in
            match w with
                | (a, _) -> a
    else
        bound(i + 1)(n)(if i % 2 == 0
        then (tx(i) + "b", [])
        else st)

let recursive said i total =
    if i == 0
    then total
    else
        said(i - 1)(total + Ashes.Text.byteLength(show(i
        |> mk
        |> every(0)(i % 7)) + show(i
        |> mk
        |> some(0)(i % 7)) + show(i
        |> mk
        |> bound(0)(i % 5))))

Ashes.IO.print(show(900
|> mk
|> every(0)(5)) + " " + show(900
|> mk
|> some(0)(6)) + " " + show(900
|> mk
|> bound(0)(4)) + " " + show(7
|> mk
|> every(0)(0)) + " " + Ashes.Text.fromInt(said(200)(0)))
