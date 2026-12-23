// expect: t900|t900|t900|t900|t900|t900/t900|t900|t900|t900|t900|t900/t900|t900|t900|t900|t900|t900|t900/t900|t900|t900|t900|t900|t900|t900|t900/t4t4t2t2/t4|t4|t900|t900/t900|t900!|t900!|t900!/1|2|3|100001/1000
let tx i = "t" + Ashes.Text.fromInt(i)

let recursive noise (i: Int) acc =
    if i <= 0
    then Ashes.Collection.List.length(acc)
    else noise(i - 1)(Ashes.Text.fromInt(i) :: acc)

let recursive count xs (n: Int) =
    match xs with
        | [] -> n
        | _ :: rest -> count(rest)(n + 1)

type Box =
    | Box(Str)
    | Empty

let recursive names xs =
    match xs with
        | [] -> []
        | Box(a) :: rest -> a :: names(rest)
        | Empty :: rest -> "e" :: names(rest)

let recursive runs xs =
    match xs with
        | [] -> []
        | f :: rest -> f(1) :: runs(rest)

// Both arms of the join are the loop's own parameter, and the joined name is the next state and
// the head of the accumulator's new cell.
let recursive viaIf i n st acc =
    if i == n
    then st :: acc
    else
        let nx =
            if i % 2 == 0
            then st
            else st
        in viaIf(i + 1)(n)(nx)(nx :: acc)

let recursive viaMatch i n st acc =
    if i == n
    then st :: acc
    else
        let nx =
            match i % 3 with
                | 0 -> st
                | 1 -> st
                | _ -> st
        in viaMatch(i + 1)(n)(nx)(nx :: acc)

// The join without a let, once as the successor and once in the cell.
let recursive direct i n st acc =
    if i == n
    then st :: acc
    else
        direct(i + 1)(n)(if i % 2 == 0
        then st
        else st)((if i % 3 == 0
        then st
        else st) :: acc)

// Two parameters joined, the joined name used as a state and inside a constructor.
let recursive twoStates i n a b acc =
    if i == n
    then Box(a) :: Box(b) :: acc
    else
        let nx =
            if i % 2 == 0
            then a
            else b
        in twoStates(i + 1)(n)(b)(nx)(Box(nx) :: acc)

// The join bound by a let in the loop's exit, read twice.
let recursive atExit i n st other =
    if i == n
    then
        let r =
            if n % 2 == 0
            then st
            else other
        in r + r
    else
        i
        |> tx
        |> atExit(i + 1)(n)(other)

let recursive atExitList i n st other =
    if i == n
    then
        let r =
            if n % 2 == 0
            then st
            else other
        in [r, r]
    else
        i
        |> tx
        |> atExitList(i + 1)(n)(other)

// A closure state, the joined name captured by the closure the accumulator takes.
let recursive closures i n (st: Int -> Str) acc =
    if i == n
    then st :: acc
    else
        let nx =
            if i % 2 == 0
            then st
            else st
        in
            closures(i + 1)(n)(nx)((given (k) -> nx(k) + "!") :: acc)

let recursive counted i n st acc =
    if i == n
    then count(st :: acc)(0)
    else
        let nx =
            if i % 2 == 0
            then st
            else st
        in counted(i + 1)(n)(nx)(nx :: acc)

let base = tx(900)

let a =
    viaIf(0)(5)(tx(900))([])

let b =
    viaMatch(0)(5)(tx(900))([])

let c =
    direct(0)(6)(tx(900))([])

let d =
    []
    |> twoStates(0)(6)(tx(900))(tx(800))
    |> names

let e =
    atExit(0)(5)(tx(900))(tx(800)) + atExit(0)(4)(tx(900))(tx(800))

let f =
    Ashes.Text.join("|")(800
    |> tx
    |> atExitList(0)(5)(tx(900))) + "|" + Ashes.Text.join("|")(800
    |> tx
    |> atExitList(0)(0)(tx(900)))

let g =
    []
    |> closures(0)(3)(given (k) -> base)
    |> runs

let h =
    [[]
    |> counted(0)(0)(tx(900))
    |> Ashes.Text.fromInt, []
    |> counted(0)(1)(tx(900))
    |> Ashes.Text.fromInt, []
    |> counted(0)(2)(tx(900))
    |> Ashes.Text.fromInt, []
    |> counted(0)(100000)(tx(900))
    |> Ashes.Text.fromInt]

let made = noise(1000)([])

let bar = Ashes.Text.join("|")

Ashes.IO.print(bar(a) + "/" + bar(b) + "/" + bar(c) + "/" + bar(d) + "/" + e + "/" + f + "/" + bar(g) + "/" + bar(h) + "/" + Ashes.Text.fromInt(made))
