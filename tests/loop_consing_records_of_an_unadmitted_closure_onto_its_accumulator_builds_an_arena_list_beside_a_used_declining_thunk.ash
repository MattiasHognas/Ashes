// expect: used! name-30name-20name-10 name-20name-10held0kept0 name-10name-20name-10held0kept0 name-21name-11 1000 4392
// The declining helper is used: called once, its result printed before the rest.
type Box =
    | reader: Int -> Str

let box (s: Str) =
    Box(reader = given (u: Int) -> s + Ashes.Text.fromInt(u))

let recursive boxes xs acc =
    match xs with
        | [] -> acc
        | head :: rest -> boxes(rest)(box(head) :: acc)

let recursive pairs xs acc =
    match xs with
        | [] -> acc
        | head :: rest -> pairs(rest)((1, box(head)) :: acc)

let recursive readAll bs acc =
    match bs with
        | [] -> acc
        | b :: rest -> readAll(rest)(acc + b.reader(0))

let recursive readPairs bs acc =
    match bs with
        | [] -> acc
        | (n, b) :: rest -> readPairs(rest)(acc + b.reader(n))

let recursive names (n: Int) (acc: List(Str)) =
    if n == 0
    then acc
    else names(n - 1)("name-" + Ashes.Text.fromInt(n) :: acc)

let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)(Ashes.Text.fromInt(n) + "-filler" :: acc)

let first =
    boxes(names(3)([]))([])

let onto =
    boxes(names(2)([]))([box("held"), box("kept")])

let more =
    boxes(names(1)([]))(onto)

let paired =
    pairs(names(2)([]))([])

let churned = churn(1000)([])

let long =
    ""
    |> readAll(boxes(names(500)([]))([]))
    |> Ashes.Text.byteLength

Ashes.IO.print(usedThunk(Unit) + " " + readAll(first)("") + " " + readAll(onto)("") + " " + readAll(more)("") + " " + readPairs(paired)("") + " " + Ashes.Text.fromInt(churned) + " " + Ashes.Text.fromInt(long))
