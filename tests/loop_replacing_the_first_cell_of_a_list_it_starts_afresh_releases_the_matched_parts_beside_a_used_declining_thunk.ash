// expect: used! 61;22;33;44; 6e; 110n8;10n11;22;33;44; 0!!!!!, v,4!,1,v,0!,1, 11;22;33;44; 71,2,7,;61,2,6,;31,2,3,;2000
// Loops replace the first cell of their list, with a matched part put back in, and start the list
// afresh when it is empty. Such a cell pops and pushes in one step, but no push was seen, so the
// list stayed in the arena and nothing gave back the reference taken for the matched part.
// Beside a used declining thunk.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let recursive churn n acc =
    match n with
        | 0 -> acc
        | _ -> churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let recursive joined xs =
    match xs with
        | [] -> ""
        | x :: rest -> x + "," + joined(rest)

let recursive pairs n acc =
    if n == 0
    then acc
    else pairs(n - 1)((n, Ashes.Text.fromInt(n)) :: acc)

let recursive replaced i n acc =
    if i == n
    then acc
    else
        match acc with
            | (_, s) :: rest -> replaced(i + 1)(n)((i, s) :: rest)
            | [] -> replaced(i + 1)(n)([(i, "e")])

let recursive popped i n acc =
    if i == n
    then acc
    else
        match acc with
            | (k, s) :: rest ->
                if i % 3 == 0
                then popped(i + 1)(n)(rest)
                else
                    if i % 3 == 1
                    then popped(i + 1)(n)((i, s) :: rest)
                    else
                        let x = "n" + Ashes.Text.fromInt(i)
                        in popped(i + 1)(n)((k * i, s) :: (k, x) :: rest)
            | [] -> popped(i + 1)(n)([(i, "e")])

let recursive texts i n acc =
    if i == n
    then acc
    else
        match acc with
            | a :: rest -> texts(i + 1)(n)(a + "!" :: rest)
            | [] -> texts(i + 1)(n)([Ashes.Text.fromInt(i)])

let recursive nested i n acc out =
    if i == n
    then out
    else
        match acc with
            | ((a, k), xs) :: rest ->
                if k % 2 == 0
                then
                    nested(i + 1)(n)(((a + "!", k + 1), a :: xs) :: rest)(Ashes.Text.fromInt(Ashes.Collection.List.length(xs)) :: out)
                else nested(i + 1)(n)(rest)(a :: out)
            | [] -> nested(i + 1)(n)([((Ashes.Text.fromInt(i), 0), ["m"]), (("v", 1), [])])(out)

let recursive lists i n acc =
    if i == n
    then acc
    else
        let x = churn(2)([Ashes.Text.fromInt(i)])
        in
            match acc with
                | (k, js) :: rest ->
                    if i % 3 == 0
                    then lists(i + 1)(n)((k, js) :: (i, x) :: rest)
                    else lists(i + 1)(n)((i, x) :: rest)
                | [] -> lists(i + 1)(n)([(i, x)])

let recursive showLists xs =
    match xs with
        | [] -> ""
        | (k, js) :: rest -> Ashes.Text.fromInt(k) + joined(js) + ";" + showLists(rest)

let recursive showPairs xs =
    match xs with
        | [] -> ""
        | (k, s) :: rest -> Ashes.Text.fromInt(k) + s + ";" + showPairs(rest)

let start = pairs(4)([])

let a = replaced(0)(7)(start)

let b = replaced(0)(7)([])

let c = popped(1)(12)(start)

let d = texts(0)(6)([])

let e = nested(0)(9)([])([])

let f = lists(0)(8)([])

let noise = churn(2000)([])

let output =
    showPairs(a) + " " + showPairs(b) + " " + showPairs(c) + " " + joined(d) + " " + joined(e) + " " + showPairs(start) + " " + showLists(f) + Ashes.Text.fromInt(Ashes.Collection.List.length(noise))

Ashes.IO.print(usedThunk(Unit) + " " + output)
