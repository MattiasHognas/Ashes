// expect: 1;1;1;1;1;1;1;1;1;q 121;364;4;4;1;121;1;7;121;2 121;364;13;13;40;40;1;7;121;1 121;364;1093;1;4;1;1;7;121;1
// A loop binds a pair over names matched out of its parameter with a let and takes it apart again in
// the let's body. The pair stays in the arena and holds a reference to the matched text; where the
// back edge copies nothing and resets nothing, or the let stands inside another let's value, that
// reference was given back by nobody. Covered: the text dropped, put into the next state, put back in
// front of the list it came from, returned, handed on as the next text, the pair written the other
// way round, three parts, a let inside a let; one round and several.
let recursive churn n acc =
    match n with
        | 0 -> acc
        | _ -> churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let recursive bytes xs acc =
    match xs with
        | [] -> acc
        | x :: t -> bytes(t)(acc * 3 + Ashes.Text.byteLength(x))

let recursive dropped i n last xs =
    if i == n
    then xs
    else
        match last with
            | (_s, h :: t) ->
                let w = (h, t)
                in
                    match w with
                        | (a, b) -> dropped(i + 1)(n)(last)(b)
            | _ -> xs

let recursive putBack i n last xs =
    if i == n
    then xs
    else
        match last with
            | (_s, h :: t) ->
                let w = (h, t)
                in
                    match w with
                        | (a, b) -> putBack(i + 1)(n)(last)(a :: b)
            | _ -> xs

let recursive collected i n last xs =
    if i == n
    then xs
    else
        match last with
            | (_s, h :: t) ->
                let w = (h, t)
                in
                    match w with
                        | (a, b) -> collected(i + 1)(n)(last)(a :: xs)
            | _ -> xs

let recursive returned i n last xs =
    if i == n
    then xs
    else
        match last with
            | (_s, h :: t) ->
                let w = (h, t)
                in
                    match w with
                        | (a, b) ->
                            if i == 4
                            then [a]
                            else returned(i + 1)(n)((3, b))(a :: xs)
            | _ -> xs

let recursive turned i n last xs =
    if i == n
    then xs
    else
        match last with
            | (_s, h :: t) ->
                let w = (t, h)
                in
                    match w with
                        | (a, b) ->
                            if i % 2 == 0
                            then turned(i + 1)(n)((3, a))(xs)
                            else turned(i + 1)(n)(last)(a)
            | _ -> xs

let recursive three i n last xs =
    if i == n
    then xs
    else
        match last with
            | (_s, h :: k :: t) ->
                let w = (h, k, t)
                in
                    match w with
                        | (a, b, c) ->
                            if i == n - 1
                            then a :: c
                            else three(i + 1)(n)((3, b :: t))(b :: c)
            | _ -> xs

let recursive inner i n last xs =
    if i == n
    then xs
    else
        match last with
            | (_s, h :: t) ->
                let r =
                    let w = (h, t)
                    in
                        match w with
                            | (a, _) -> a
                in inner(i + 1)(n)(last)([r])
            | _ -> xs

let recursive beside i n last xs =
    if i == n
    then xs
    else
        match last with
            | (_s, h :: t) ->
                let w = (h + "!", h)
                in
                    match w with
                        | (a, b) -> beside(i + 1)(n)((1, t))([a, b])
            | _ -> xs

let recursive text i n last st =
    if i == n
    then st
    else
        match last with
            | (_s, h :: k :: t) ->
                let w = (h, k)
                in
                    match w with
                        | (a, b) ->
                            if i % 3 == 0
                            then text(i + 1)(n)(last)(b)
                            else text(i + 1)(n)(last)(a)
            | _ -> st

let recursive valued i n last sum =
    if i == n
    then sum
    else
        let r =
            match last with
                | (_s, h :: t) ->
                    let w = (h, t)
                    in
                        match w with
                            | (_, b) -> b
                | _ -> []
        in
            []
            |> Ashes.Collection.List.append(r)
            |> valued(i + 1)(n)(last)

let state x = (12, churn(6)([]))

let show n =
    Ashes.Text.fromInt(bytes(dropped(0)(n)(state(0))(["q"]))(0)) + ";" + Ashes.Text.fromInt(bytes(putBack(0)(n)(state(0))(["q"]))(0)) + ";" + Ashes.Text.fromInt(bytes(collected(0)(n)(state(0))(["q"]))(0)) + ";" + Ashes.Text.fromInt(bytes(returned(0)(n)(state(0))(["q"]))(0)) + ";" + Ashes.Text.fromInt(bytes(turned(0)(n)(state(0))(["q"]))(0)) + ";" + Ashes.Text.fromInt(bytes(three(0)(n)(state(0))(["q"]))(0)) + ";" + Ashes.Text.fromInt(bytes(inner(0)(n)(state(0))(["q"]))(0)) + ";" + Ashes.Text.fromInt(bytes(beside(0)(n)(state(0))(["q"]))(0)) + ";" + Ashes.Text.fromInt(bytes(valued(0)(n)(("s", churn(6)([])))(["q"]))(0)) + ";" + text(0)(n)(state(0))("q")

Ashes.IO.print(show(0) + " " + show(1) + " " + show(2) + " " + show(6))
