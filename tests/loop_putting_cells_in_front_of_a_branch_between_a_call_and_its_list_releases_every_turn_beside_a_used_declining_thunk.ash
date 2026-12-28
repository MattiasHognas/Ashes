// expect: used! 2 1 1 2 5 2 2 0 3 0 6 5 6 4 7 6 4 1 4 1 8 6 10 5 9 10 8 2 7 2 14 12 11 5 11 14 10 3 8 3 16 13 22 5 15 18 14 4 11 4 24 21 29 5 15 22 16 5 12 5 26 22 30 5 15 26 20 6 15 6 / 32 44 32 500
// A loop puts cells in front of a choice between a list a call builds and its own accumulator, or
// the rest of the list it walks: in an if, a match, three ways, with more cells inside the branch,
// with a matched head as an inner cell, and beside a second accumulator. The accumulator stayed in
// the arena, where each turn copied it whole and no list a call had built was released.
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

let recursive branchTail k acc =
    if k == 0
    then acc
    else
        branchTail(k - 1)(Name(Ashes.Text.fromInt(k)) :: Name(Ashes.Text.fromInt(k)) :: (if k % 2 == 0
        then
            Ashes.Collection.List.append(cells2(k)([]))(acc)
        else acc))

let recursive cellInBranch k acc =
    if k == 0
    then acc
    else
        cellInBranch(k - 1)(Name(Ashes.Text.fromInt(k)) :: (if k % 2 == 0
        then
            Name(Ashes.Text.fromInt(k)) :: Ashes.Collection.List.append(cells2(k)([]))(acc)
        else acc))

let recursive matchTail k acc =
    if k == 0
    then acc
    else
        matchTail(k - 1)(Name(Ashes.Text.fromInt(k)) :: (match k % 3 with
            | 0 ->
                Ashes.Collection.List.append(cells2(k)([]))(acc)
            | 1 -> acc
            | _ ->
                Jobs(churn(k)([])) :: Ashes.Collection.List.append(cells2(k)([]))(acc)))

let recursive threeWays k acc =
    if k == 0
    then acc
    else
        threeWays(k - 1)(Name(Ashes.Text.fromInt(k)) :: (if k % 2 == 0
        then
            []
            |> cells2(1)
            |> Ashes.Collection.List.append(acc)
        else
            if k % 3 == 0
            then []
            else
                Name(Ashes.Text.fromInt(k)) :: acc))

let recursive innerHead i n acc =
    if i == n
    then acc
    else
        match acc with
            | x :: rest ->
                if i == 4
                then
                    x :: Name("a") :: Ashes.Collection.List.append(cells2(3)([]))(rest)
                else
                    innerHead(i + 1)(n)(Name("q") :: x :: Ashes.Collection.List.append(cells2(1)([]))(rest))
            | [] -> innerHead(i + 1)(n)([Name("first")])

let recursive twiceInner i n acc =
    if i == n
    then acc
    else
        match acc with
            | x :: rest ->
                twiceInner(i + 1)(n)(Name("q") :: x :: x :: Ashes.Collection.List.append(cells2(2)([]))(rest))
            | [] -> twiceInner(i + 1)(n)([Name("f"), Name("g")])

let recursive branchOverWalked i n acc =
    if i == n
    then acc
    else
        match acc with
            | x :: rest ->
                branchOverWalked(i + 1)(n)(x :: x :: (if i % 2 == 0
                then
                    Ashes.Collection.List.append(cells2(2)([]))(acc)
                else x :: rest))
            | [] -> branchOverWalked(i + 1)(n)([Name("f"), Name("g")])

let recursive besideAnother i n acc best =
    if i == n
    then best
    else
        match acc with
            | x :: rest ->
                besideAnother(i + 1)(n)(x :: Name("n") :: (if i % 2 == 0
                then
                    Ashes.Collection.List.append(cells2(2)([]))(rest)
                else rest))(x :: best)
            | [] -> besideAnother(i + 1)(n)([Name("f"), Name("g")])(best)

let recursive bothKept i n acc best =
    if i == n
    then (acc, best)
    else
        match acc with
            | x :: rest ->
                bothKept(i + 1)(n)(x :: Name("n") :: (if i % 2 == 0
                then
                    Ashes.Collection.List.append(cells2(2)([]))(rest)
                else rest))(x :: best)
            | [] ->
                bothKept(i + 1)(n)(Name("f") :: (if i % 2 == 0
                then cells2(2)([])
                else acc))(best)

let recursive all k acc =
    if k == 0
    then acc
    else
        match bothKept(0)(k)([])([]) with
            | (a, b) ->
                all(k - 1)(total(branchTail(k)([]))(0) :: total(cellInBranch(k)([]))(0) :: total(matchTail(k)([]))(0) :: total(threeWays(k)([]))(0) :: total(innerHead(0)(k)([]))(0) :: total(twiceInner(0)(k)([]))(0) :: total(branchOverWalked(0)(k)([]))(0) :: total(besideAnother(0)(k)([])([]))(0) :: total(a)(0) :: total(b)(0) :: acc)

let recursive joined xs =
    match xs with
        | [] -> ""
        | x :: rest -> Ashes.Text.fromInt(x) + " " + joined(rest)

let kept =
    []
    |> branchTail(4)
    |> branchOverWalked(0)(6)

let answers = all(7)([])

let noise = cells2(500)([])

Ashes.IO.print(usedThunk(Unit) + " " + joined(answers) + "/ " + Ashes.Text.fromInt(total(kept)(0)) + " " + Ashes.Text.fromInt(total(innerHead(0)(5)(kept))(0)) + " " + Ashes.Text.fromInt(total(kept)(0)) + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(noise)))
