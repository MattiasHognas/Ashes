// expect: t900:t900,t901|t0:t0|t6:t6|t4:t4,x,t4#N|St2:t2|N|St8:t8#2970
let text i = Ashes.Text.trim("  t" + Ashes.Text.fromInt(i) + " ")

let pair i = (text(i), [text(i), text(i + 1)])

let maybePair i =
    if i % 4 == 3
    then None
    else
        i
        |> pair
        |> Some

let show v =
    match v with
        | (s, js) -> s + ":" + Ashes.Text.join(",")(js)

let showMaybe v =
    match v with
        | Some(p) -> "S" + show(p)
        | None -> "N"

let recursive once i n st =
    if i == n
    then st
    else
        once(i + 1)(n)(if i % 2 == 0
        then
            match maybePair(i) with
                | Some(x) ->
                    match x with
                        | (s, _) -> (s, [s])
                | None -> st
        else st)

let recursive longer i n st =
    if i == n
    then st
    else
        longer(i + 1)(n)(match pair(i) with
            | (s, js) -> (s, [s, "x", s]))

let recursive inside i n st =
    if i == n
    then st
    else
        inside(i + 1)(n)(match maybePair(i) with
            | Some((s, _)) -> Some((s, [s]))
            | None -> None)

let kept =
    [900
    |> pair
    |> once(0)(0), 900
    |> pair
    |> once(0)(1), 900
    |> pair
    |> once(0)(8), 900
    |> pair
    |> longer(0)(5)]

let keptMaybe =
    [inside(0)(0)(None), inside(0)(3)(None), 900
    |> maybePair
    |> inside(0)(4), inside(0)(9)(None)]

let recursive burn n acc =
    if n == 0
    then acc
    else burn(n - 1)(text(n) :: acc)

let noise =
    []
    |> burn(1000)
    |> Ashes.Collection.List.length

let recursive rounds i acc =
    if i == 100
    then acc
    else
        rounds(i + 1)(acc + Ashes.Text.byteLength(show(1
        |> pair
        |> once(0)(i % 7)) + show(2
        |> pair
        |> longer(0)(i % 7)) + showMaybe(inside(0)(i % 7)(None))))

Ashes.IO.print(Ashes.Text.join("|")(Ashes.Collection.List.map(show)(kept)) + "#" + Ashes.Text.join("|")(Ashes.Collection.List.map(showMaybe)(keptMaybe)) + "#" + Ashes.Text.fromInt(noise + rounds(0)(0)))
