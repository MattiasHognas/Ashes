// expect: t1,t2t1,t3t2t1,t4t3t2t1,| t1,z,t2t1,t3t2t1,| 1t1,2t2t1,3t3t2t1,| t1,t2t1,t3t2t1,| 2 | t1,t2t1,t3t2t1,
// The next state of a loop is of a type with a field of the type itself and holds a list written
// out over texts a call makes: the copy the back edge takes of such a state is made by a function of
// the type, which takes references of its own, so the list's own go back. A text beside a literal, a
// state inside the state, pairs, a list of lists, many rounds, and a function inside another one.
type Tree =
    | Tree(List(Str), Maybe(Tree))

type Pairs =
    | Pairs(List((Int, Str)), Maybe(Pairs))

type Lists =
    | Lists(List(List(Str)), Maybe(Lists))

let recursive names (k: Int) (acc: Str) =
    if k <= 0
    then acc
    else names(k - 1)(acc + "t" + Ashes.Text.fromInt(k))

let recursive tree (x: Tree) =
    match x with
        | Tree(t :: _, Some(rest)) -> t + "," + tree(rest)
        | Tree(t :: _, None) -> t
        | Tree([], _) -> ""

let recursive pairs (x: Pairs) =
    match x with
        | Pairs((n, t) :: _, Some(rest)) -> Ashes.Text.fromInt(n) + t + "," + pairs(rest)
        | Pairs((_, t) :: _, None) -> t
        | Pairs([], _) -> ""

let recursive lists (x: Lists) =
    match x with
        | Lists((t :: _) :: _, Some(rest)) -> t + "," + lists(rest)
        | _ -> ""

let recursive texts (i: Int) (s: Tree) =
    if i <= 0
    then s
    else
        Some(s)
        |> Tree([names(i)(""), "k"])
        |> texts(i - 1)

let recursive twice (i: Int) (s: Tree) =
    if i <= 0
    then s
    else
        if i == 2
        then
            Some(Tree([names(i)("")])(Some(s)))
            |> Tree(["z"])
            |> twice(i - 1)
        else
            Some(s)
            |> Tree([names(i)("")])
            |> twice(i - 1)

let recursive paired (i: Int) (s: Pairs) =
    if i <= 0
    then s
    else
        Some(s)
        |> Pairs([(i, names(i)("")), (1, "k")])
        |> paired(i - 1)

let recursive listed (i: Int) (s: Lists) =
    if i <= 0
    then s
    else
        Some(s)
        |> Lists([[names(i)("")], ["k", names(1)("")]])
        |> listed(i - 1)

let recursive replaced (i: Int) (s: Tree) =
    if i <= 0
    then s
    else
        None
        |> Tree([names(i % 3 + 1)("")])
        |> replaced(i - 1)

let nested (z: Int) =
    (let label (i: Int) = names(i * z)("")
    in
        let recursive inner (i: Int) (s: Tree) =
            if i <= 0
            then s
            else
                Some(s)
                |> Tree([label(i)])
                |> inner(i - 1)
        in
            None
            |> Tree([])
            |> inner(3)
            |> tree)

let long =
    None
    |> Tree([])
    |> replaced(3000)
    |> tree
    |> Ashes.Text.byteLength

Ashes.IO.print(tree(None
|> Tree([])
|> texts(4)) + "| " + tree(None
|> Tree([])
|> twice(3)) + "| " + pairs(None
|> Pairs([])
|> paired(3)) + "| " + lists(None
|> Lists([])
|> listed(3)) + "| " + Ashes.Text.fromInt(long / 2) + " | " + nested(1))
