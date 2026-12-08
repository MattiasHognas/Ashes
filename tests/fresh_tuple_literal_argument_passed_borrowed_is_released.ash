// expect: 320|1,2,3,qq,|48|abababab|aab,ab,|xy|1000|40000

type Entry =
    | key: Str
    | count: Int

let step (n: Int) (state: (Str, List(Entry))) =
    match state with
        | (text, entries) -> (text, Entry(key = Ashes.Text.fromInt(n), count = n) :: entries)

let recursive threaded (n: Int) (state: (Str, List(Entry))) =
    if n == 0
    then
        match state with
            | (text, entries) -> Ashes.Text.byteLength(text) * Ashes.Collection.List.length(entries)
    else
        state
        |> step(n)
        |> threaded(n - 1)

let recursive threadedKeys (n: Int) (state: (Str, List(Entry))) =
    if n == 0
    then
        match state with
            | (_, entries) ->
                Ashes.Collection.List.map(given (e) -> e.key)(entries)
    else
        state
        |> step(n)
        |> threadedKeys(n - 1)

let recursive widen (n: Int) (text: Str) =
    if n == 0
    then text
    else widen(n - 1)(text + text)

let recursive measure (n: Int) (state: (Str, List(Str))) =
    if n == 0
    then
        match state with
            | (text, items) -> Ashes.Text.byteLength(text) * (1 + Ashes.Collection.List.length(items))
    else
        match state with
            | (text, items) -> measure(n - 1)((text, items))

let recursive keepText (n: Int) (state: (Str, List(Str))) =
    if n == 0
    then
        match state with
            | (text, _) -> text
    else keepText(n - 1)(state)

let recursive keepItems (n: Int) (state: (Str, List(Str))) =
    match state with
        | (text, items) ->
            if n == 0
            then items
            else keepItems(n - 1)((text, items))

let firstOf (pair: (Str, Int)) =
    match pair with
        | (s, _) -> s

let recursive churn (i: Int) (acc: List(Str)) =
    if i == 0
    then Ashes.Collection.List.length(acc)
    else churn(i - 1)(Ashes.Text.fromInt(i) :: acc)

let recursive join (xs: List(Str)) =
    match xs with
        | [] -> ""
        | x :: rest -> x + "," + join(rest)

let recursive repeat (i: Int) (acc: Int) =
    if i == 0
    then acc
    else
        repeat(i - 1)(acc + measure(3)((widen(2)("ab"), [widen(1)("c")])) / 8 * 8 - 8 + Ashes.Text.byteLength(keepText(2)((widen(1)("xy"), []))) * 8)

let m = measure(5)((widen(2)("ab"), [widen(1)("c"), "d"]))

let t = keepText(4)((widen(2)("ab"), [widen(1)("c")]))

let items = keepItems(3)(("zz", [widen(1)("a") + "b", "ab"]))

let f = firstOf((widen(0)("x") + "y", 3))

let th = threaded(20)((widen(3)("ab"), []))

let tk = threadedKeys(3)((widen(2)("ef"), [Entry(key = widen(1)("q"), count = 1)]))

let spent = churn(1000)([])

Ashes.IO.print(Ashes.Text.fromInt(th) + "|" + join(tk) + "|" + Ashes.Text.fromInt(m * 2) + "|" + t + "|" + join(items) + "|" + f + "|" + Ashes.Text.fromInt(spent) + "|" + Ashes.Text.fromInt(repeat(1000)(0)))
