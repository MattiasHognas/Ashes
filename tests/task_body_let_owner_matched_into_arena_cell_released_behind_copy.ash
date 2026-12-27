// expect: Et1 Ot2,t3 Et2 Ot1,t1 t1 1797
let tx i = "t" + Ashes.Text.fromInt(i)

let ls i =
    if i % 5 == 4
    then []
    else [tx(i), tx(i + 1)]

let show v =
    match v with
        | Ok(js) -> "O" + Ashes.Text.join(",")(js)
        | Error(e) -> "E" + e

let headOf i (st: Result(Str, List(Str))) =
    async(let js = [tx(i), tx(i + 1)]
    in
        match js with
            | h :: _ -> Error(h)
            | [] -> st)

let tailOf i (st: Result(Str, List(Str))) =
    async(let js = [tx(i), tx(i + 1), tx(i + 2)]
    in
        match js with
            | _ :: rest -> Ok(rest)
            | [] -> st)

let wrapped i (st: Result(Str, List(Str))) =
    async(let w = ls(i)
    in
        match w with
            | s :: js ->
                let a =
                    let x = Ok(js)
                    in
                        match x with
                            | Ok(h :: _) -> Error(h)
                            | Ok([]) -> Ok([])
                            | Error(e) -> Ok([e])
                in
                    let b = a
                    in b
            | [] -> st)

let numbers i =
    async(let ns = [[i, i + 1], [i + 2]]
    in
        match ns with
            | _ :: rest -> rest
            | [] -> [])

let measured i =
    async(let js = [tx(i), tx(i + 1)]
    in
        match js with
            | h :: _ -> Ashes.Text.byteLength(h)
            | [] -> 0)

let inner i (st: Result(Str, List(Str))) =
    async(let n =
        let js = [tx(i), tx(i + 1)]
        in
            match js with
                | h :: _ -> Error(h)
                | [] -> st
    in
        match n with
            | Error(e) -> Ok([e, e])
            | Ok(_) -> n)

let thunk i =
    async(let js = [tx(i), tx(i + 1)]
    in
        match js with
            | h :: _ ->
                given (u: Unit) -> h
            | [] ->
                given (u: Unit) -> "none")

let ran t fallback =
    match Ashes.Task.run(t) with
        | Ok(r) -> r
        | Error(_) -> fallback

let sumOf ns =
    Ashes.Collection.List.foldLeft(given (a) ->
        given (xs) -> a + Ashes.Collection.List.length(xs))(0)(ns)

let recursive rounds i acc =
    if i == 60
    then acc
    else
        let st = Ok([tx(i + 100)])
        in
            rounds(i + 1)(acc + Ashes.Text.byteLength(st
            |> ran(headOf(i)(st))
            |> show) + Ashes.Text.byteLength(st
            |> ran(tailOf(i)(st))
            |> show) + Ashes.Text.byteLength(st
            |> ran(wrapped(i)(st))
            |> show) + sumOf(ran(numbers(i))([])) + ran(measured(i))(-1) + Ashes.Text.byteLength(st
            |> ran(inner(i)(st))
            |> show) + Ashes.Text.byteLength(ran(thunk(i))(given (u: Unit) -> "z")(Unit)))

Ashes.IO.print(show(ran(headOf(1)(Ok([])))(Ok([]))) + " " + show(ran(tailOf(1)(Ok([])))(Ok([]))) + " " + show(ran(wrapped(1)(Ok([])))(Ok([]))) + " " + show(ran(inner(1)(Ok([])))(Ok([]))) + " " + ran(thunk(1))(given (u: Unit) -> "z")(Unit) + " " + Ashes.Text.fromInt(rounds(0)(0)))
