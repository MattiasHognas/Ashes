// expect: used! 8,;c,c,c,4,;c,c,c,0,; 8:4,;4:c,4,c,4,c,4,0,;0:c,0,c,0,c,0,m,; 8;c,c,4,;c,c,c,0,; n!,k, cc;st; n,6,n,n,0,z,z,z,z,; c,4,;c,c,c,0,;8,;c,c,c,4,;c,c,c,0,;8,;c,c,c,4,;c,c,c,0,;2000
// Loops push a head built from parts matched out of the list they walk: a list grown by a cell,
// inside a pair or a constructor, or a branch answering a text, a pair or a list. The head took a
// reference to each part, and the copy the back edge makes of it took its own, so the first ones
// were given back by nothing.
// Beside a used declining thunk.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

type Val =
    | Name(Str)
    | Jobs(List(Str))

let recursive churn n acc =
    match n with
        | 0 -> acc
        | _ -> churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let recursive joined xs =
    match xs with
        | [] -> ""
        | x :: rest -> x + "," + joined(rest)

let recursive lists xs =
    match xs with
        | [] -> ""
        | x :: rest -> joined(x) + ";" + lists(rest)

let recursive grown i n acc =
    if i == n
    then acc
    else
        match acc with
            | xs :: rest ->
                if i % 4 == 0
                then grown(i + 1)(n)([Ashes.Text.fromInt(i)] :: acc)
                else grown(i + 1)(n)(("c" :: xs) :: rest)
            | [] -> grown(i + 1)(n)([Ashes.Text.fromInt(i)] :: acc)

let recursive inPairs i n acc =
    if i == n
    then acc
    else
        match acc with
            | (a, xs) :: rest ->
                if i % 4 == 0
                then inPairs(i + 1)(n)((Ashes.Text.fromInt(i), [a]) :: acc)
                else inPairs(i + 1)(n)((a, "c" :: a :: xs) :: rest)
            | [] -> inPairs(i + 1)(n)((Ashes.Text.fromInt(i), ["m"]) :: acc)

let recursive inCells i n acc =
    if i == n
    then acc
    else
        match acc with
            | Jobs(xs) :: rest ->
                if i % 4 == 0
                then
                    inCells(i + 1)(n)(Name(Ashes.Text.fromInt(i)) :: acc)
                else inCells(i + 1)(n)(Jobs("c" :: xs) :: rest)
            | Name(s) :: rest -> inCells(i + 1)(n)(Jobs(s :: []) :: rest)
            | [] -> inCells(i + 1)(n)(Jobs([Ashes.Text.fromInt(i)]) :: acc)

let recursive chosen i n acc =
    if i == n
    then acc
    else
        match acc with
            | a :: rest ->
                chosen(i + 1)(n)((if i % 3 == 0
                then a
                else
                    if i % 3 == 1
                    then "n"
                    else a + "!") :: rest)
            | [] -> chosen(i + 1)(n)(Ashes.Text.fromInt(i) :: "k" :: acc)

let recursive chosenPairs i n acc =
    if i == n
    then acc
    else
        match acc with
            | (a, b) :: rest ->
                chosenPairs(i + 1)(n)((if i % 2 == 0
                then (b, a)
                else (a, "c")) :: rest)
            | [] -> chosenPairs(i + 1)(n)((Ashes.Text.fromInt(i), "r" + Ashes.Text.fromInt(i)) :: ("s", "t") :: acc)

let recursive chosenLists i n acc =
    if i == n
    then acc
    else
        match acc with
            | xs :: rest ->
                chosenLists(i + 1)(n)((if i % 2 == 0
                then
                    (if i % 3 == 0
                    then Ashes.Text.fromInt(i)
                    else "n") :: xs
                else Ashes.Collection.List.append(xs)(["z"])) :: rest)
            | [] -> chosenLists(i + 1)(n)([Ashes.Text.fromInt(i)] :: acc)

let recursive showCells xs =
    match xs with
        | [] -> ""
        | Name(s) :: rest -> s + ";" + showCells(rest)
        | Jobs(js) :: rest -> joined(js) + ";" + showCells(rest)

let recursive showLists xs =
    match xs with
        | [] -> ""
        | (a, js) :: rest -> a + ":" + joined(js) + ";" + showLists(rest)

let recursive showPairs xs =
    match xs with
        | [] -> ""
        | (a, b) :: rest -> a + b + ";" + showPairs(rest)

let a = grown(0)(9)([])

let b = inPairs(0)(9)([])

let c = inCells(0)(9)([])

let d = chosen(0)(9)([])

let e = chosenPairs(0)(8)([])

let f = chosenLists(0)(9)([])

let noise = churn(2000)([])

let output =
    lists(a) + " " + showLists(b) + " " + showCells(c) + " " + joined(d) + " " + showPairs(e) + " " + lists(f) + " " + lists(grown(0)(6)(a)) + lists(a) + Ashes.Text.fromInt(Ashes.Collection.List.length(noise))

Ashes.IO.print(usedThunk(Unit) + " " + output)
