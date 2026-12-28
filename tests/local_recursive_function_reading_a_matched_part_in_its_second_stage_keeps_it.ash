// expect: St900#St0#St0#St8 / t900!#t0/t3#t0/t3#t8 / t900#t0#t0#t8 / 900#0#0#8 / t900,1#t0,1#t0,1#t8,1 / St100#St108
type Hold =
    | Fn(Str, Unit -> Str)
    | Plain(Str)

let tx i = "t" + Ashes.Text.fromInt(i)

let cl s =
    given (u: Unit) -> s

let elements mk i =
    if i % 4 == 3
    then []
    else [mk(i), mk(i + 100)]

let rows show walk n0 =
    Ashes.Text.join("#")([0
    |> walk
    |> show, 1
    |> walk
    |> show, n0
    |> walk
    |> show, 9
    |> walk
    |> show])

let showMaybe v =
    match v with
        | Some(s) -> "S" + s
        | None -> "N"

let recursive maybes i n st =
    if i == n
    then st
    else
        match elements(given (k) ->
            k
            |> tx
            |> Some)(i) with
            | q :: _ ->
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
                    |> maybes(i + 1)(n)
            | [] -> maybes(i + 1)(n)(st)

let showHold v =
    match v with
        | Fn(s, f) -> s + "/" + f(Unit)
        | Plain(s) -> s

let hold i =
    if i % 4 == 0 && i % 8 == 0 && i > 0
    then
        i
        |> tx
        |> Plain
    else
        i + 3
        |> tx
        |> cl
        |> Fn(tx(i))

let recursive holds i n st =
    if i == n
    then st
    else
        match elements(hold)(i) with
            | q :: _ ->
                let a0 = q
                in
                    let recursive inner j a =
                        if j == 2
                        then a
                        else
                            inner(j + 1)(if j == 0
                            then a0
                            else a)
                    in
                        st
                        |> inner(i % 2)
                        |> holds(i + 1)(n)
            | [] -> holds(i + 1)(n)(st)

let recursive texts i n st =
    if i == n
    then st
    else
        match elements(tx)(i) with
            | q :: _ ->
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
                    |> texts(i + 1)(n)
            | [] -> texts(i + 1)(n)(st)

let recursive numbers i n st =
    if i == n
    then st
    else
        match elements(given (k) -> k)(i) with
            | q :: _ ->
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
                    |> numbers(i + 1)(n)
            | [] -> numbers(i + 1)(n)(st)

let recursive lists i n st =
    if i == n
    then st
    else
        match elements(given (k) -> [tx(k), "1"])(i) with
            | q :: _ ->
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
                    |> lists(i + 1)(n)
            | [] -> lists(i + 1)(n)(st)

let recursive seconds i n st =
    if i == n
    then st
    else
        match elements(given (k) ->
            k
            |> tx
            |> Some)(i) with
            | _ :: q :: _ ->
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
                    |> seconds(i + 1)(n)
            | _ -> seconds(i + 1)(n)(st)

let maybeRows =
    rows(showMaybe)(given (n) ->
        900
        |> tx
        |> Some
        |> maybes(0)(n))(2)

let holdRows =
    rows(showHold)(given (n) -> holds(0)(n)(Plain("t900!")))(2)

let textRows =
    rows(given (s) -> s)(given (n) ->
        900
        |> tx
        |> texts(0)(n))(2)

let numberRows =
    rows(given (k) -> Ashes.Text.fromInt(k))(given (n) -> numbers(0)(n)(900))(2)

let listRows =
    rows(Ashes.Text.join(","))(given (n) -> lists(0)(n)([tx(900), "1"]))(2)

let secondRows =
    showMaybe(seconds(0)(2)(None)) + "#" + showMaybe(seconds(0)(9)(None))

[maybeRows, holdRows, textRows, numberRows, listRows, secondRows]
|> Ashes.Text.join(" / ")
|> Ashes.IO.print
