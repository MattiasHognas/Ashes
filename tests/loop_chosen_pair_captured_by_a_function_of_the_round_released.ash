// expect: p:t1,t2|p:t1,t2|t4:t1,t2|t1:t1,t2|t1:|t1.:t1,t2t0.:t0,t1t1.:t1,t2
// Each round matches a pair out of the state, and a recursive function defined in the round captures
// it. The pair holds a reference to the state's list, given back when the round ends.
let tx i = "t" + Ashes.Text.fromInt(i)

let mk i = (tx(i), [tx(i), tx(i + 1)])

let show v =
    match v with
        | (s, js) -> s + ":" + Ashes.Text.join(",")(js)

let recursive replaced i n st =
    if i == n
    then st
    else
        let q =
            match st with
                | (s, js) -> ("p", js)
        in
            let recursive inner j a =
                if j == 2
                then a
                else
                    inner(j + 1)(if j == 0
                    then q
                    else a)
            in
                st
                |> inner(i % 2)
                |> replaced(i + 1)(n)

let recursive kept i n st =
    if i == n
    then st
    else
        let q =
            let x = mk(i)
            in
                match x with
                    | (s, _) ->
                        match st with
                            | (_, js) -> (s, js)
        in
            let recursive inner j a =
                if j == 2
                then a
                else inner(j + 1)(q)
            in
                st
                |> inner(0)
                |> kept(i + 1)(n)

let recursive whole i n st =
    if i == n
    then st
    else
        let q =
            match st with
                | (s, js) ->
                    if i == 1
                    then (s, [])
                    else (s, js)
        in
            let recursive inner j a =
                if j == 2
                then a
                else inner(j + 1)(q)
            in
                st
                |> inner(1)
                |> whole(i + 1)(n)

let recursive read i n acc st =
    if i == n
    then acc
    else
        let q =
            match st with
                | (s, js) -> (s + ".", js)
        in
            i
            |> mk
            |> read(i + 1)(n)(acc + show(q))

let shown =
    [1
    |> mk
    |> replaced(0)(1)
    |> show, 1
    |> mk
    |> replaced(0)(4)
    |> show, 1
    |> mk
    |> kept(0)(5)
    |> show, 1
    |> mk
    |> whole(0)(1)
    |> show, 1
    |> mk
    |> whole(0)(3)
    |> show, 1
    |> mk
    |> read(0)(3)("")]

shown
|> Ashes.Text.join("|")
|> Ashes.IO.print
