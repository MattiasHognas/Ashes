// expect: cdcdcdcd|ghghii,j,|klkl|qq,rs,|tutuvv,|ww|1000
// A fresh tuple or list literal passed borrowed to a function whose result keeps one of its parts
// (a loop returning the tuple's string, the tuple itself, its list) is released after the call
// once the result holds the parts it keeps; the results are read after 1,000 further allocations.
type Entry =
    | key: Str
    | count: Int

let step (n: Int) (state: (Str, List(Entry))) =
    match state with
        | (text, entries) -> (text, Entry(key = Ashes.Text.fromInt(n), count = n) :: entries)

let recursive threadedText (n: Int) (state: (Str, List(Entry))) =
    if n == 0
    then
        match state with
            | (text, _) -> text
    else
        state
        |> step(n)
        |> threadedText(n - 1)

let recursive threadedEntries (n: Int) (state: (Str, List(Entry))) =
    if n == 0
    then
        match state with
            | (_, entries) -> entries
    else
        state
        |> step(n)
        |> threadedEntries(n - 1)

let recursive widen (n: Int) (text: Str) =
    if n == 0
    then text
    else widen(n - 1)(text + text)

let ident (p: (Str, List(Str))) = p

let firstOf (p: (Str, List(Str))) =
    match p with
        | (s, _) -> s

let restOf (p: (Str, List(Str))) =
    match p with
        | (_, r) -> r

let recursive keepPair (n: Int) (p: (Str, List(Str))) =
    if n == 0
    then p
    else keepPair(n - 1)(p)

let headOf (xs: List(Str)) =
    match xs with
        | [] -> "none"
        | x :: _ -> x

let recursive churn (i: Int) (acc: List(Str)) =
    if i == 0
    then Ashes.Collection.List.length(acc)
    else churn(i - 1)(Ashes.Text.fromInt(i) :: acc)

let recursive keys (es: List(Entry)) =
    match es with
        | [] -> ""
        | e :: rest -> e.key + "," + keys(rest)

let recursive join (xs: List(Str)) =
    match xs with
        | [] -> ""
        | x :: rest -> x + "," + join(rest)

let a = threadedText(5)((widen(2)("cd"), [Entry(key = widen(1)("k"), count = 1)]))

let c = ident((widen(1)("gh"), [widen(1)("i"), "j"]))

let d = firstOf((widen(1)("kl"), [widen(1)("n")]))

let e = restOf((widen(1)("op"), [widen(1)("q"), widen(0)("r") + "s"]))

let f = keepPair(4)((widen(1)("tu"), [widen(1)("v")]))

let g = headOf(widen(1)("w") :: [widen(0)("x") + "y"])

let churned = churn(1000)([])

match c with
    | (ct, cs) ->
        match f with
            | (ft, fs) -> Ashes.IO.print(a + "|" + ct + join(cs) + "|" + d + "|" + join(e) + "|" + ft + join(fs) + "|" + g + "|" + Ashes.Text.fromInt(churned))
