// expect: 3840
// A handle sits in a function whose parameter the arm's post calls after the resumed work, so the
// post cannot own its captures and is an arena closure; every function that may run while it is
// pending keeps its cells in the arena. Such a function builds a list literal over call results
// (`[tx(i), tx(i + 1)]`), over a text a `let` owns, over lists of them, and a constructor over a
// text a `let` owns. The call results are counted texts and an arena cell releases nothing, so
// each cell stores an arena copy and the counted text is released where the cell is built.
type Tree =
    | Leaf
    | Node(Tree, Str, Tree)

capability Op =
    | op : List(Str) -> Unit

let tx i = "t" + Ashes.Text.fromInt(i)

let recursive pair i =
    if i < 0
    then pair(-i)
    else [tx(i), tx(i + 1)]

let recursive bound i =
    if i < 0
    then bound(-i)
    else
        let s = tx(i)
        in
            let t = tx(i + 1)
            in [s, t, s + t]

let recursive nested i =
    if i < 0
    then nested(-i)
    else [[tx(i)], [tx(i + 1), "k"]]

let recursive leaves i =
    if i < 0
    then leaves(-i)
    else
        let s = tx(i)
        in
            [Node(Leaf)(s)(Leaf), Node(Leaf)(tx(i + 1))(Leaf)]

let recursive textBytes xs acc =
    match xs with
        | [] -> acc
        | x :: rest -> textBytes(rest)(acc + Ashes.Text.byteLength(x))

let recursive nestedBytes xss acc =
    match xss with
        | [] -> acc
        | xs :: rest ->
            acc
            |> textBytes(xs)
            |> nestedBytes(rest)

let recursive leafBytes ts acc =
    match ts with
        | [] -> acc
        | Node(_, s, _) :: rest -> leafBytes(rest)(acc + Ashes.Text.byteLength(s))
        | Leaf :: rest -> leafBytes(rest)(acc)

let step i =
    textBytes(pair(i))(0) + textBytes(bound(i))(0) + nestedBytes(nested(i))(0) + leafBytes(leaves(i))(0)

let recursive loop i n acc =
    if i == n
    then acc
    else
        loop(i + 1)(n)(acc + step(i) + (let m = pair(i + 8)
        in
            let u = Op.op(m)
            in 1))

let run (f: List(Str) -> Int) =
    handle loop(0)(8)(0) with
        | Op.op(a) ->
            match resume(Unit) with
                | r -> r + f(a)
        | return(r) -> r

let recursive rounds i acc =
    if i == 20
    then acc
    else
        rounds(i + 1)(acc + run(given (xs) -> Ashes.Collection.List.length(xs) + i - i))

0
|> rounds(0)
|> Ashes.Text.fromInt
|> Ashes.IO.print
