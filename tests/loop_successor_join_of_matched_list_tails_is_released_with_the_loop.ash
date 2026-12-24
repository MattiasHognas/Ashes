// expect: t1,t2|t5,t6|first|t4|#z,t3|z,t8|first#1907
type Item =
    | Name(Str)
    | Zero

let text i = "t" + Ashes.Text.fromInt(i)

let texts i = [text(i), text(i + 1), text(i + 2)]

let items i =
    [i
    |> text
    |> Name, Zero, i + 2
    |> text
    |> Name]

let maybeTexts i =
    if i % 4 == 3
    then None
    else
        i
        |> texts
        |> Some

let maybeItems i =
    if i % 4 == 3
    then None
    else
        i
        |> items
        |> Some

let showItem r =
    match r with
        | Name(s) -> s
        | Zero -> "z"

let show v = Ashes.Text.join(",")(v)

let showItems v =
    v
    |> Ashes.Collection.List.map(showItem)
    |> show

let recursive tails i n st =
    if i == n
    then st
    else
        match maybeTexts(i) with
            | Some(x) ->
                if i % 2 == 0
                then
                    tails(i + 1)(n)(match x with
                        | _ :: t -> t
                        | [] -> [])
                else tails(i + 1)(n)(st)
            | None -> tails(i + 1)(n)(st)

let recursive itemTails i n st =
    if i == n
    then st
    else
        match maybeItems(i) with
            | Some(x) ->
                itemTails(i + 1)(n)(match x with
                    | _ :: t -> t
                    | [] -> [])
            | None -> itemTails(i + 1)(n)(st)

let recursive wholeOrTail i n st =
    if i == n
    then st
    else
        match maybeTexts(i) with
            | Some(x) ->
                wholeOrTail(i + 1)(n)(match x with
                    | _ :: _ :: t -> t
                    | _ -> x)
            | None -> wholeOrTail(i + 1)(n)([])

let kept = [tails(0)(1)([]), tails(0)(5)([]), tails(0)(0)(["first"]), wholeOrTail(0)(3)([]), wholeOrTail(0)(4)(["old"])]

let keptItems = [itemTails(0)(2)([]), itemTails(0)(8)([]), itemTails(0)(0)([Name("first")])]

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
        rounds(i + 1)(acc + Ashes.Text.byteLength(show(tails(0)(i % 7)([])) + showItems(itemTails(0)(i % 7)([])) + show(wholeOrTail(0)(i % 7)([]))))

Ashes.IO.print(Ashes.Text.join("|")(Ashes.Collection.List.map(show)(kept)) + "#" + Ashes.Text.join("|")(Ashes.Collection.List.map(showItems)(keptItems)) + "#" + Ashes.Text.fromInt(noise + rounds(0)(0)))
