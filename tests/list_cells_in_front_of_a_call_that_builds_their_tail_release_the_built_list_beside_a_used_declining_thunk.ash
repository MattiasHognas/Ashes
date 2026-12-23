// expect: used! 3 4 3 4 3 3 5 7 7 9 7 9 7 7 6 19 12 15 12 15 12 12 7 26 18 22 18 22 18 18 8 38 25 30 25 30 25 25 9 45 / 1 69 500 127
// Cells of a type that may hold a function are put in front of a list a call builds: two or more
// cells at a self call, bound by a let first, inside an argument, over a grown accumulator, from
// a loop exit, and answered, paired or captured by helpers. The cells stay in the arena and
// release nothing, so the built list kept its own reference for the rest of the program.
// Beside a used declining thunk.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

type R =
    | Name(Str)
    | Jobs(List(Str))
    | Two(Str, List(Str))
    | Fn(Int -> Int)

let recursive churn n acc =
    match n with
        | 0 -> acc
        | _ -> churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let weight a =
    match a with
        | Name(s) -> Ashes.Text.byteLength(s)
        | Jobs(js) -> Ashes.Collection.List.length(js)
        | Two(s, js) -> Ashes.Collection.List.length(js)
        | Fn(f) -> f(0)

let recursive total xs acc =
    match xs with
        | [] -> acc
        | x :: rest -> total(rest)(acc + weight(x))

let mk v =
    []
    |> churn(3)
    |> Two("s")

let build k =
    (let names = churn(k)([])
    in
        let z = Two("k")(names)
        in
            if k > 3
            then z
            else
                let y = z
                in y)

let recursive cells2 n acc =
    if n == 0
    then acc
    else
        cells2(n - 1)(Name(Ashes.Text.fromInt(n)) :: acc)

let same xs = xs

let front xs =
    match xs with
        | _ :: rest -> rest
        | [] -> []

let recursive twoCells k acc =
    if k == 0
    then acc
    else
        twoCells(k - 1)(Name(Ashes.Text.fromInt(k)) :: Name(Ashes.Text.fromInt(k)) :: Ashes.Collection.List.append(cells2(k)([]))(acc))

let recursive mixedCells k acc =
    if k == 0
    then acc
    else
        mixedCells(k - 1)(Name(Ashes.Text.fromInt(k)) :: Jobs(churn(k)([])) :: Two("a")(churn(1)([])) :: Ashes.Collection.List.append(cells2(k)([]))(acc))

let recursive boundFirst k acc =
    if k == 0
    then acc
    else
        if k % 2 == 0
        then
            boundFirst(k - 1)(Name(Ashes.Text.fromInt(k)) :: Name(Ashes.Text.fromInt(k)) :: Ashes.Collection.List.append(cells2(k)([]))(acc))
        else
            let more =
                Name(Ashes.Text.fromInt(k)) :: Name(Ashes.Text.fromInt(k)) :: Ashes.Collection.List.append(cells2(k)([]))(acc)
            in boundFirst(k - 1)(more)

let recursive passedOn k acc =
    if k == 0
    then acc
    else
        passedOn(k - 1)(Name(Ashes.Text.fromInt(k)) :: Ashes.Collection.List.append(Name(Ashes.Text.fromInt(k)) :: Name(Ashes.Text.fromInt(k)) :: Ashes.Collection.List.append(cells2(k)([]))([]))(acc))

let recursive behindGrown k acc =
    if k == 0
    then acc
    else
        behindGrown(k - 1)(Name(Ashes.Text.fromInt(k)) :: Name(Ashes.Text.fromInt(k)) :: Ashes.Collection.List.append(acc)(cells2(k)([])))

let recursive ownWalk k acc =
    if k == 0
    then acc
    else
        ownWalk(k - 1)(Name(Ashes.Text.fromInt(k)) :: Name(Ashes.Text.fromInt(k)) :: cells2(k)(acc))

let recursive fromExit i n acc =
    if i == n
    then
        Name("a") :: Ashes.Collection.List.append(cells2(3)([]))(acc)
    else fromExit(i + 1)(n)(Name("q") :: acc)

let ends acc =
    Name("a") :: Name("b") :: Ashes.Collection.List.append(cells2(3)([]))(acc)

let middle acc =
    (let more = Name("m") :: ends(acc)
    in
        match more with
            | _ :: rest -> Name("x") :: rest
            | [] -> [])

let wrap acc =
    Two("w")([Name("a") :: ends(acc)
    |> Ashes.Collection.List.length
    |> Ashes.Text.fromInt])

let paired acc = (Name("a") :: ends(acc), Name("k") :: Ashes.Collection.List.append(acc)([]))

let lazily acc =
    (let more = Name("l") :: ends(acc)
    in
        given (n) -> total(more)(n))

let recursive outer k acc =
    if k == 0
    then acc
    else
        match paired(acc) with
            | (a, b) ->
                (if k % 2 == 0
                then a
                else b)
                |> middle
                |> outer(k - 1)

let len xs =
    xs
    |> Ashes.Collection.List.length
    |> Ashes.Text.fromInt

let recursive all k acc =
    if k == 0
    then acc
    else
        all(k - 1)(len(twoCells(k)([])) :: len(mixedCells(k)([])) :: len(boundFirst(k)([])) :: len(passedOn(k)([])) :: len(behindGrown(k)([])) :: len(ownWalk(k)([])) :: len(fromExit(0)(k)([])) :: len(outer(k)([])) :: acc)

let recursive joined xs =
    match xs with
        | [] -> ""
        | x :: rest -> x + " " + joined(rest)

let one =
    []
    |> twoCells(3)
    |> outer(5)

let two = middle(one)

let f = lazily(two)

let answers = all(5)([])

let noise = cells2(500)([])

Ashes.IO.print(usedThunk(Unit) + " " + joined(answers) + "/ " + Ashes.Text.fromInt(two
|> wrap
|> weight) + " " + Ashes.Text.fromInt(f(0)) + " " + len(noise) + " " + Ashes.Text.fromInt(1
|> f
|> total(one)))
