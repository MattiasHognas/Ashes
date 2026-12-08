// expect: 1,2,3,m,|1,2,3,|m,|m,|q,m,|z,|1000
// A loop returning the list a pattern binding matched out of its tuple parameter
// (`| (_, entries) -> entries`) hands over the reference the match arm retained: the result is
// returned as it is, not retained again. The tuples are fresh or let-bound and released after the
// call; the results are read after 1,000 further allocations.
type Entry =
    | key: Str
    | count: Int

let recursive threaded (n: Int) (state: (Str, List(Entry))) =
    if n == 0
    then
        match state with
            | (_, entries) -> entries
    else
        match state with
            | (text, entries) -> threaded(n - 1)((text, Entry(key = Ashes.Text.fromInt(n), count = n) :: entries))

let pick (state: (Str, List(Entry))) =
    match state with
        | (_, entries) -> entries

let pickOr (flag: Bool) (state: (Str, List(Entry))) =
    if flag
    then
        match state with
            | (_, entries) -> entries
    else [Entry(key = "z", count = 0)]

let recursive widen (n: Int) (text: Str) =
    if n == 0
    then text
    else widen(n - 1)(text + text)

let recursive keys (es: List(Entry)) =
    match es with
        | [] -> ""
        | e :: rest -> e.key + "," + keys(rest)

let recursive churn (i: Int) (acc: List(Str)) =
    if i == 0
    then Ashes.Collection.List.length(acc)
    else churn(i - 1)(Ashes.Text.fromInt(i) :: acc)

let shared = (widen(1)("ef"), [Entry(key = widen(0)("m"), count = 1)])

let a = threaded(3)(shared)

let b = threaded(3)((widen(1)("gh"), []))

let c = pick(shared)

let d = pickOr(true)((widen(1)("ij"), [Entry(key = "m", count = 2)]))

let e = threaded(0)((widen(1)("kl"), [Entry(key = widen(0)("q"), count = 1), Entry(key = "m", count = 2)]))

let f = pickOr(false)(shared)

let churned = churn(1000)([])

Ashes.IO.print(keys(a) + "|" + keys(b) + "|" + keys(c) + "|" + keys(d) + "|" + keys(e) + "|" + keys(f) + "|" + Ashes.Text.fromInt(churned))
