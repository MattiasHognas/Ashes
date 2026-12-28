// expect: t4:/t2:|t104:/q|t5:/k0,t900:;t950:,t900:;t950:,t1:,t2:,t2:,t4:|990
let tx i = "t" + Ashes.Text.fromInt(i)

let sp p =
    match p with
        | (s, js) -> s + ":" + Ashes.Text.join(",")(js)

let mk i = [(tx(i), []), (tx(i + 50), [])]

let mks i = [mk(i), mk(i + 100), mk(i + 200)]

let show v =
    v
    |> Ashes.Collection.List.map(sp)
    |> Ashes.Text.join(";")

let part (x: List((Str, List(Str)))) =
    match x with
        | p :: _ -> [p]
        | [] -> []

// The state is the answer of a call over the whole matched value, or the state before.
let recursive whole i n st k =
    if i == n
    then show(st) + "/" + k(1)
    else
        match mk(i) with
            | x ->
                let a = part(x)
                in
                    whole(i + 1)(n)(if i % 2 == 0
                    then a
                    else st)(given (j: Int) -> show(st))

// The matched value is a part of a call's list, and one arm hands both states on.
let recursive inner i n st k =
    if i == n
    then show(st) + "/" + k(1)
    else
        match mks(i) with
            | _ :: x :: _ ->
                let a = part(x)
                in
                    inner(i + 1)(n)(if i % 2 == 0
                    then a
                    else st)(given (j: Int) -> "q")
            | _ -> inner(i + 1)(n)(st)(k)

// Every state so far is kept by the closure behind the next one.
let recursive chained i n st k =
    if i == n
    then show(st) + "/" + k(1)
    else
        match mk(i) with
            | x ->
                let a = part(x)
                in
                    chained(i + 1)(n)(if i % 3 == 0
                    then st
                    else a)(given (j: Int) -> k(j) + "," + show(st))

let walkWhole n =
    whole(0)(n)(mk(900))(given (j: Int) -> "k0")

let walkInner n =
    inner(0)(n)(mk(900))(given (j: Int) -> "k0")

let walkChained n =
    chained(0)(n)(mk(900))(given (j: Int) -> "k0")

let recursive rounds i acc =
    if i == 20
    then acc
    else
        rounds(i + 1)(acc + Ashes.Text.byteLength(walkWhole(i % 7)) + Ashes.Text.byteLength(walkInner(i % 7)) + Ashes.Text.byteLength(walkChained(i % 7)))

let total =
    0
    |> rounds(0)
    |> Ashes.Text.fromInt

[walkWhole(5), walkInner(5), walkChained(6), total]
|> Ashes.Text.join("|")
|> Ashes.IO.print
