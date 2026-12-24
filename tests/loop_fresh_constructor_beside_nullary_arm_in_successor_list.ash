// expect: t2:c1,e|t24:c1,t24:c1,z|t6:c1#1316
type Entry =
    | Two(Str, List(Str))
    | Zero

let text i = "t" + Ashes.Text.fromInt(i)

let recursive grown k n acc =
    match n with
        | 0 -> acc
        | _ -> grown(k)(n - 1)("c" + Ashes.Text.fromInt(n) :: acc)

let entry i =
    match i % 4 with
        | 2 ->
            []
            |> grown(i)(1)
            |> Two(text(i))
        | _ -> Zero

let chosen i =
    if i % 3 == 0
    then
        []
        |> grown(i)(1)
        |> Two(text(i))
    else Zero

let showEntry r =
    match r with
        | Two(s, js) -> s + ":" + Ashes.Text.join(",")(js)
        | Zero -> "z"

let show v =
    match v with
        | r :: _ -> showEntry(r)
        | [] -> "e"

let recursive byMatch i n st =
    if i == n
    then st
    else byMatch(i + 1)(n)([entry(i)])

let recursive byIf i n st =
    if i == n
    then st
    else byIf(i + 1)(n)([chosen(i)])

let kept = [byMatch(0)(3)([]), byMatch(0)(0)([])]

let others = [byIf(0)(25)([]), byIf(23)(25)([]), byIf(0)(0)([Zero])]

let noise =
    []
    |> grown(1)(1000)
    |> Ashes.Collection.List.length

let recursive rounds i acc =
    if i == 200
    then acc
    else
        rounds(i + 1)(acc + Ashes.Text.byteLength([]
        |> byMatch(0)(i % 7)
        |> show))

Ashes.IO.print(Ashes.Text.join(",")(Ashes.Collection.List.map(show)(kept)) + "|" + Ashes.Text.join(",")(Ashes.Collection.List.map(show)(others)) + "|" + show(byIf(0)(7)([])) + "#" + Ashes.Text.fromInt(noise + rounds(0)(0)))
