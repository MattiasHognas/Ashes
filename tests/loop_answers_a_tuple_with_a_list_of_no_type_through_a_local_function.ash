// expect: 1t1:#6t6x:#1t1:#1t1t1t3t5:#6t6:t6#1t1:#1t1:#500
// The tuple a round builds holds an empty list nothing says the element type of, and a local function
// that is generic in it answers either that tuple, as it is, or the one it was handed.
let tx i = "t" + Ashes.Text.fromInt(i)

let mk i = (i, tx(i), [tx(i), tx(i + 1)])

let show (v: (Int, Str, List(Str))) =
    match v with
        | (k, s, js) -> Ashes.Text.fromInt(k) + s + ":" + Ashes.Text.join(",")(js)

let recursive burn n acc =
    if n == 0
    then acc
    else burn(n - 1)(tx(n) :: acc)

let recursive state i n st =
    if i == n
    then st
    else
        let q =
            match st with
                | (k, s, _) -> (k, s, [])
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
                |> state(i + 1)(n)

let recursive made i n st =
    if i == n
    then st
    else
        let q =
            match mk(i) with
                | (k, s, _) -> (k, s + "x", [])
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
                |> made(i + 1)(n)

let recursive called i n st =
    if i == n
    then st
    else
        let q =
            match st with
                | (k, s, _) -> (k, s, [])
        in
            let f =
                given (j) ->
                    if j == 0
                    then q
                    else st
            in
                i % 2
                |> f
                |> called(i + 1)(n)

let recursive grown i n st =
    if i == n
    then st
    else
        let q =
            match st with
                | (k, s, _) ->
                    (k, if i % 2 == 0
                    then s
                    else s + tx(i), [])
        in
            let f =
                given (j) ->
                    if j < 2
                    then q
                    else st
            in
                let r = f(i % 2)
                in grown(i + 1)(n)(r)

let recursive rebuilt i n st =
    if i == n
    then st
    else
        let q =
            match mk(i - i % 2 - i % 3) with
                | (k, s, _) -> (k, s, [])
        in
            let recursive inner j a =
                if j == 2
                then a
                else
                    inner(j + 1)(if j == 0
                    then q
                    else a)
            in
                match inner(0)(st) with
                    | (k, s, js) -> rebuilt(i + 1)(n)((k, s, tx(i) :: js))

let recursive chosen i n st =
    if i == n
    then st
    else
        let q =
            match st with
                | (k, s, _) -> (k, s, [])
        in
            let recursive inner j a =
                if j == 2
                then a
                else
                    inner(j + 1)(if j == 0
                    then q
                    else a)
            in
                chosen(i + 1)(n)(if i % 3 == 0
                then q
                else inner(i % 2)(st))

let recursive left i n st =
    if i == n
    then st
    else
        let q =
            match st with
                | (k, s, _) -> (k, s, [])
        in
            let recursive inner j a =
                if j == 2
                then a
                else
                    inner(j + 1)(if j == 0
                    then q
                    else a)
            in
                if i % 4 == 3
                then inner(0)(st)
                else
                    st
                    |> inner(i % 2)
                    |> left(i + 1)(n)

let rows =
    [1
    |> mk
    |> state(0)(7)
    |> show, 1
    |> mk
    |> made(0)(7)
    |> show, 1
    |> mk
    |> called(0)(7)
    |> show, 1
    |> mk
    |> grown(0)(7)
    |> show, 1
    |> mk
    |> rebuilt(0)(7)
    |> show, 1
    |> mk
    |> chosen(0)(7)
    |> show, 1
    |> mk
    |> left(0)(7)
    |> show] |> Ashes.Text.join("#")

let noise =
    []
    |> burn(500)
    |> Ashes.Collection.List.length

Ashes.IO.print(rows + "#" + Ashes.Text.fromInt(noise))
