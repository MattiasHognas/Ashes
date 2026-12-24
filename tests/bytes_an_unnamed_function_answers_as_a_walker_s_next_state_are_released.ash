// expect: used! t7-..t7 t14-..t14 t14-..t14 t3 1742
let thunk f x =
    given (_u) -> f(x)

let storedThunks =
    [thunk(given (s: Str) -> s + "!")("used"), thunk(given (s: Str) -> s + "?")("kept")]

let usedThunk =
    match storedThunks with
        | t :: _ -> t
        | [] ->
            thunk(given (s: Str) -> s + "?")("none")

let mk i = Ashes.Byte.fromText("t" + Ashes.Text.fromInt(i))

let text b =
    b
    |> Ashes.Byte.length
    |> Ashes.Byte.subText(b)(0)

let recursive walkOver fs last =
    match fs with
        | [] -> last
        | f :: rest ->
            1
            |> f
            |> walkOver(rest)

let recursive walkBeside fs last text =
    match fs with
        | [] -> (last, text)
        | f :: rest ->
            walkBeside(rest)(f(1))(text + ".")

let step i (st: Bytes) =
    if i % 3 == 0
    then st
    else mk(i * 7)

let walk n =
    (let st =
        n + 40
        |> mk
        |> step(n)
    in
        let fs =
            [given (_x) -> st, given (x) -> step(n + x)(st)]
        in
            match walkBeside(fs)(mk(901))("-") with
                | (last, dots) ->
                    text(900
                    |> mk
                    |> walkOver(fs)) + dots + text(last))

let recursive rounds i acc =
    if i == 200
    then acc
    else
        rounds(i + 1)(acc + Ashes.Text.byteLength(walk(i % 7)))

Ashes.IO.print(usedThunk(Unit) + " " + walk(0) + " " + walk(1) + " " + walk(2) + " " + text(3
|> mk
|> walkOver([])) + " " + Ashes.Text.fromInt(rounds(0)(0)))
