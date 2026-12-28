// expect: t900|t4|t2!|t900|t3t3|t8|t1.|t900.#t3/t6#2526
let text i = "t" + Ashes.Text.fromInt(i)

let keeping s =
    given (u: Unit) -> s

let made i =
    i
    |> text
    |> keeping

let maybeMade i =
    if i % 4 == 3
    then None
    else
        i
        |> made
        |> Some

let recursive byIf i n st =
    if i == n
    then st
    else
        byIf(i + 1)(n)(if i % 2 == 0
        then
            let s = made(i)(Unit)
            in
                given (u: Unit) -> s
        else st)

let recursive byMatch i n st =
    if i == n
    then st
    else
        byMatch(i + 1)(n)(match maybeMade(i) with
            | Some(x) ->
                let s = x(Unit)
                in
                    given (u: Unit) -> s + "!"
            | None -> st)

let recursive nested i n st =
    if i == n
    then st
    else
        nested(i + 1)(n)(if i % 5 == 4
        then st
        else
            if i % 2 == 0
            then
                let s = made(i)(Unit)
                in
                    given (u: Unit) -> s
            else
                let s = text(i)
                in
                    given (u: Unit) -> s + s)

let recursive swapping i n st other =
    if i == n
    then st(Unit) + "/" + other(Unit)
    else
        swapping(i + 1)(n)(if i % 3 == 0
        then
            let s = made(i)(Unit)
            in
                given (u: Unit) -> s
        else other)(st)

let recursive wrapping i n st =
    if i == n
    then st
    else
        wrapping(i + 1)(n)(if i % 3 == 0
        then
            given (u: Unit) -> st(Unit) + "."
        else
            if i % 3 == 1
            then
                let s = made(i)(Unit)
                in
                    given (u: Unit) -> s
            else st)

let kept =
    [900
    |> made
    |> byIf(0)(0), 900
    |> made
    |> byIf(0)(5), 900
    |> made
    |> byMatch(0)(4), 900
    |> made
    |> byMatch(3)(4), 900
    |> made
    |> nested(0)(5), 900
    |> made
    |> nested(0)(9), 900
    |> made
    |> wrapping(0)(4), 900
    |> made
    |> wrapping(0)(1)]

let recursive burn n acc =
    if n == 0
    then acc
    else burn(n - 1)(text(n) :: acc)

let noise =
    []
    |> burn(1000)
    |> Ashes.Collection.List.length

let call f = f(Unit)

let recursive rounds i acc =
    if i == 100
    then acc
    else
        rounds(i + 1)(acc + Ashes.Text.byteLength(call(1
        |> made
        |> byIf(0)(i % 7)) + call(2
        |> made
        |> byMatch(0)(i % 7)) + call(3
        |> made
        |> nested(0)(i % 7)) + swapping(0)(i % 7)(made(4))(made(5)) + call(6
        |> made
        |> wrapping(0)(i % 7))))

Ashes.IO.print(Ashes.Text.join("|")(Ashes.Collection.List.map(call)(kept)) + "#" + swapping(0)(8)(made(1))(made(2)) + "#" + Ashes.Text.fromInt(noise + rounds(0)(0)))
