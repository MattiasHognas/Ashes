// expect: t0,t1/t2 t1/t1ab7ab7 /2ab7,3ab7,4ab7 t3/((xab7)) /2ab7,3ab7,4ab7 t8/((xab7)) 4314
type Hold =
    | Ls(List(Str), Int -> Str)
    | Plain(Str)

let unit = "ab" + Ashes.Text.fromInt(7)

let recursive padded (n: Int) (text: Str) =
    if n == 0
    then text
    else padded(n - 1)(text + unit)

let recursive upTo (n: Int) (last: Int) =
    if n > last
    then []
    else Ashes.Text.fromInt(n) + unit :: upTo(n + 1)(last)

let recursive depth (n: Int) (text: Str) =
    if n == 0
    then text + unit
    else "(" + depth(n - 1)(text) + ")"

let trimmed i = Ashes.Text.trim("  t" + Ashes.Text.fromInt(i) + " ")

let made i =
    match i % 5 with
        | 0 ->
            Ls([trimmed(i), trimmed(i + 1)])(given (k: Int) -> trimmed(k + i))
        | 1 ->
            Ls([trimmed(i)])(given (k: Int) ->
                i
                |> trimmed
                |> padded(k))
        | 2 ->
            Ls([])(given (k: Int) ->
                k + 2
                |> upTo(k)
                |> Ashes.Text.join(","))
        | 3 ->
            Ls([trimmed(i)])(given (k: Int) -> depth(k)("x"))
        | _ ->
            i
            |> trimmed
            |> Plain

let show v =
    match v with
        | Ls(names, name) -> Ashes.Text.join(",")(names) + "/" + name(2)
        | Plain(text) -> text

let many i =
    if i % 4 == 3
    then []
    else [made(i), made(i + 101)]

let one i =
    i
    |> made
    |> async

let first i (other: Hold) =
    async(
        match many(i) with
            | value :: _ -> value
            | [] -> other
    )

let recursive walk i n (value: Hold) =
    async(
        if i == n
        then value
        else
            match await first(i)(value) with
                | Error(_) -> value
                | Ok(next) ->
                    match await walk(i + 1)(n)(next) with
                        | Ok(last) -> last
                        | Error(_) -> value
    )

let answer task =
    match Ashes.Task.run(task) with
        | Ok(value) -> show(value)
        | Error(_) -> "error"

let recursive rounds i total =
    if i == 0
    then total
    else
        rounds(i - 1)(total + Ashes.Text.byteLength(i
        |> one
        |> answer) + Ashes.Text.byteLength(i
        |> made
        |> walk(0)(i % 7)
        |> answer))

Ashes.IO.print(answer(one(0)) + " " + answer(one(1)) + " " + answer(one(2)) + " " + answer(one(3)) + " " + answer(4
|> made
|> walk(0)(3)) + " " + answer(8
|> made
|> walk(3)(4)) + " " + Ashes.Text.fromInt(rounds(200)(0)))
