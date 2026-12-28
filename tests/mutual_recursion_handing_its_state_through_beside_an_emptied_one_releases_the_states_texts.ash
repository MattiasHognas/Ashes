// expect: heron900 1276
// The group takes its state at one type; the state it hands through holds the texts of its caller,
// though a round may replace it by a value whose list is empty at any type.
type Kept(a) =
    | Kept(Int, List(a))

let named i = "heron" + Ashes.Text.fromInt(i)

let make (i: Int) = Kept(i)([named(i), named(i + 1)])

let emptied (x: Kept(Str)) =
    match x with
        | Kept(k, _) -> Kept(k + 100)([])

let show v =
    match v with
        | Kept(k, js) -> Ashes.Text.fromInt(k) + ":" + Ashes.Text.join(",")(js)

let recursive ping i n st =
    if i == n
    then st
    else
        let a =
            i
            |> make
            |> emptied
        in
            pong(i + 1)(n)(if i % 2 == 0
            then a
            else st)
and pong i n st =
    if i == n
    then st
    else ping(i + 1)(n)(st)

let walk n =
    900
    |> make
    |> ping(0)(n)

let head (n: Int) =
    match walk(n) with
        | Kept(_, h :: _) -> h
        | Kept(_, []) -> "none"

let listed (n: Int) =
    match [walk(n)] with
        | v :: _ -> show(v)
        | [] -> ""

let recursive rounds i acc =
    if i == 100
    then acc
    else
        rounds(i + 1)(acc + Ashes.Text.byteLength(listed(i % 5)) + Ashes.Text.byteLength(head(i % 3)))

Ashes.IO.print(head(0) + " " + Ashes.Text.fromInt(rounds(0)(0)))
