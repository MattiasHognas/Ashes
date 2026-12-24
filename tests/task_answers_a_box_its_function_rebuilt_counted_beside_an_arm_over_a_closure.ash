// expect: t0,t1/t2 t1 t2t3 t1 2542
type Hold =
    | Ls(List(Str), Int -> Str)
    | Plain(Str)
    | Both(Str, Str)

let text i = "t" + Ashes.Text.fromInt(i)

let made i =
    match i % 3 with
        | 0 ->
            Ls([text(i), text(i + 1)])(given (k: Int) -> text(k + i))
        | 1 ->
            i
            |> text
            |> Plain
        | _ ->
            i + 1
            |> text
            |> Both(text(i))

let show v =
    match v with
        | Ls(names, name) -> Ashes.Text.join(",")(names) + "/" + name(2)
        | Plain(word) -> word
        | Both(left, right) -> left + right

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
        |> walk(0)(i % 5)
        |> answer))

Ashes.IO.print(answer(one(0)) + " " + answer(one(1)) + " " + answer(one(2)) + " " + answer(4
|> made
|> walk(0)(2)) + " " + Ashes.Text.fromInt(rounds(200)(0)))
