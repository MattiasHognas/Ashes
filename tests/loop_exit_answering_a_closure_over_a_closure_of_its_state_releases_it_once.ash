// expect: t1. t1. t1. t1. t1!~t1! h/t1? # t7. t7. t7. t7. t7!~t7! h/t7? # t8. t8. t8. t8,t17 t28,t37~t8! h/t8? # 6796
type Hold =
    | Hold(Str, Unit -> Str)
    | Empty

let tx i = "t" + Ashes.Text.fromInt(i)

let cl s =
    given (u: Unit) -> s

let mk i =
    i
    |> tx
    |> cl

let mks i = [mk(i), mk(i + 9)]

let showAll fs =
    fs
    |> Ashes.Collection.List.map(given (f) -> f(Unit))
    |> Ashes.Text.join(",")

let showHold h =
    match h with
        | Hold(s, f) -> s + "/" + f(Unit)
        | Empty -> "-"

let recursive bare i n st =
    if i == n
    then
        let w =
            (given (u: Unit) -> st(Unit) + ".", i)
        in
            match w with
                | (f, _) -> f
    else
        i
        |> mk
        |> bare(i + 1)(n)

let recursive head i n st =
    if i == n
    then
        match st with
            | f :: _ ->
                [given (u: Unit) -> f(Unit) + "."]
            | [] -> []
    else
        i
        |> mks
        |> head(i + 1)(n)

let recursive through i n st =
    if i == n
    then
        let w =
            (match st with
                | f :: _ ->
                    [given (u: Unit) -> f(Unit) + "."]
                | [] -> [], i)
        in
            match w with
                | (a, _) -> a
    else
        let r =
            if i % 3 == 0
            then st
            else mks(i)
        in through(i + 1)(n)(r)

let recursive chosen i n st =
    if i == n
    then
        let w =
            ((i, match st with
                | f :: _ ->
                    [given (u: Unit) -> f(Unit) + "."]
                | [] -> []), st)
        in
            match w with
                | ((k, a), b) ->
                    if k % 2 == 1
                    then b
                    else a
    else
        let r =
            if i % 3 == 0
            then st
            else mks(i)
        in chosen(i + 1)(n)(r)

let recursive beside i n st other =
    if i == n
    then
        match st with
            | f :: _ ->
                let g =
                    given (u: Unit) -> f(Unit) + "!"
                in
                    let held =
                        if i % 2 == 0
                        then [g]
                        else other
                    in (held, g)
            | [] -> ([], mk(0))
    else
        let r =
            if i % 3 == 0
            then st
            else mks(i)
        in
            i + 20
            |> mks
            |> beside(i + 1)(n)(r)

let recursive held i n st =
    if i == n
    then
        let w =
            (match st with
                | f :: _ ->
                    Hold("h")(given (u: Unit) -> f(Unit) + "?")
                | [] -> Empty, i)
        in
            match w with
                | (a, _) -> a
    else
        let r =
            if i % 3 == 0
            then st
            else mks(i)
        in held(i + 1)(n)(r)

let shown i n =
    (let pair =
        match i + 1
        |> mks
        |> beside(0)(n)(mks(i)) with
            | (fs, g) -> showAll(fs) + "~" + g(Unit)
    in
        Ashes.Text.join(" ")([bare(0)(n)(mk(i))(Unit), i
        |> mks
        |> head(0)(n)
        |> showAll, i
        |> mks
        |> through(0)(n)
        |> showAll, i
        |> mks
        |> chosen(0)(n)
        |> showAll, pair, i
        |> mks
        |> held(0)(n)
        |> showHold]))

let recursive rounds i acc =
    if i == 200
    then acc
    else
        rounds(i + 1)(acc + Ashes.Text.byteLength(shown(i)(i % 9)))

Ashes.IO.print(shown(1)(0) + " # " + shown(1)(8) + " # " + shown(1)(9) + " # " + Ashes.Text.fromInt(rounds(0)(0)))
