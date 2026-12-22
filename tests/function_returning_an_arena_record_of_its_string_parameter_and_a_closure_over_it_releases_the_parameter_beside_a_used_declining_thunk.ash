// expect: used! x73bcd8 name-37name-27name-17 eral5lit4name-37name-27name-17 name-3name-3name-38name-2name-2name-28name-1name-1name-18 name-37name-27name-17 1000 4392
// The declining helper is used: called once, its result printed before the rest.
type Box =
    | name: Str
    | run: Int -> Int

type Pair =
    | first: Str
    | inner: Box
    | again: Str

let box h =
    Box(name = h, run = given (n) -> n + Ashes.Text.length(h))

let nested h =
    Pair(first = h, inner = Box(name = h, run = given (n) -> n + Ashes.Text.length(h)), again = h)

let trimmed h =
    Box(name = Ashes.Text.substring(h)(1)(3), run = given (n) -> n + Ashes.Text.length(h))

let recursive boxes xs acc =
    match xs with
        | [] -> acc
        | head :: rest -> boxes(rest)(box(head) :: acc)

let recursive pairs xs acc =
    match xs with
        | [] -> acc
        | head :: rest -> pairs(rest)(nested(head) :: acc)

let recursive names bs acc =
    match bs with
        | [] -> acc
        | b :: rest ->
            names(rest)(acc + b.name + Ashes.Text.fromInt(b.run(1)))

let recursive pairNames bs acc =
    match bs with
        | [] -> acc
        | Pair { first = f, inner = Box { name = n, run = r }, again = a } :: rest ->
            pairNames(rest)(acc + f + n + a + Ashes.Text.fromInt(r(2)))

let recursive strs (n: Int) (acc: List(Str)) =
    if n == 0
    then acc
    else strs(n - 1)("name-" + Ashes.Text.fromInt(n) :: acc)

let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)(Ashes.Text.fromInt(n) + "-filler" :: acc)

let source = strs(3)([])

let once = box("x" + Ashes.Text.fromInt(7))

let held = boxes(source)([])

let more = boxes(["lit", "eral"])(held)

let deep = pairs(source)([])

let cut = trimmed("abcdef" + Ashes.Text.fromInt(1))

let churned = churn(1000)([])

let long =
    ""
    |> names(boxes(strs(500)([]))([]))
    |> Ashes.Text.byteLength

Ashes.IO.print(usedThunk(Unit) + " " + names([once, cut])("") + " " + names(held)("") + " " + names(more)("") + " " + pairNames(deep)("") + " " + names(boxes(source)([]))("") + " " + Ashes.Text.fromInt(churned) + " " + Ashes.Text.fromInt(long))
