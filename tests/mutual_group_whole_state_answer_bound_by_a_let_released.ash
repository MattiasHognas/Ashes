// expect: Sa901 | Sa901 Sa901 Sa901 | a7,b7 a7,b7 | 3:x9 3:x9 | 4 | 2200
// Two functions calling each other in tail position hand a state through untouched and answer it.
// Each group is used at one type alone, and that type is the whole state: an option of a text, a
// list of texts, a tuple. The answer is bound by a top-level let, by a let inside a function, and
// held in a list literal; 200 more rounds bind it and take its size.
let mk i =
    if i % 4 == 0
    then None
    else Some("a" + Ashes.Text.fromInt(i))

let show v =
    match v with
        | Some(s) -> "S" + s
        | None -> "N"

let recursive ping i n st =
    if i == n
    then st
    else pong(i + 1)(n)(st)
and pong i n st =
    if i == n
    then st
    else ping(i + 1)(n)(st)

let walk n =
    901
    |> mk
    |> ping(0)(n)

let recursive left i n st =
    if i == n
    then st
    else right(i + 1)(n)(st)
and right i n st =
    if i == n
    then st
    else left(i + 1)(n)(st)

let texts n = left(0)(n)(["a" + Ashes.Text.fromInt(n), "b" + Ashes.Text.fromInt(n)])

let recursive tick i n st =
    if i == n
    then st
    else tock(i + 1)(n)(st)
and tock i n st =
    if i == n
    then st
    else tick(i + 1)(n)(st)

let pair n = tick(0)(n)((n, "x" + Ashes.Text.fromInt(n * 3)))

let showPair p =
    match p with
        | (k, s) -> Ashes.Text.fromInt(k) + ":" + s

let twice n =
    (let held = pair(n)
    in showPair(held) + " " + showPair(held))

let kept = walk(3)

let several = [walk(0), walk(1), walk(4)]

let lists = [texts(7), texts(7)]

let recursive rounds i acc =
    if i == 200
    then acc
    else
        let state = walk(i % 7)
        in
            let both = texts(i % 5)
            in
                rounds(i + 1)(acc + Ashes.Text.byteLength(show(state)) + Ashes.Collection.List.length(both) + Ashes.Text.byteLength(i % 3
                |> pair
                |> showPair))

Ashes.IO.print(show(kept) + " | " + Ashes.Text.join(" ")(Ashes.Collection.List.map(show)(several)) + " | " + Ashes.Text.join(" ")(Ashes.Collection.List.map(Ashes.Text.join(","))(lists)) + " | " + twice(3) + " | " + Ashes.Text.fromInt(Ashes.Collection.List.length(several) + 1) + " | " + Ashes.Text.fromInt(rounds(0)(0)))
