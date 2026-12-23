// expect: used! 25 3084 3296 pbcdabcdef18pbcdabcdef28pbcdabcdef38 1000
// The declining helper is used: called once, its result printed before the rest.
type LBox =
    | names: List(Str)
    | run: Int -> Int

type Rec =
    | label: Str
    | id: Int

type RBox =
    | item: Rec
    | get: Int -> Int

let sizeOf (xs: List(Str)) =
    match xs with
        | [] -> 0
        | x :: _ -> Ashes.Text.byteLength(x)

let lbox (h: List(Str)) =
    LBox(names = h, run = given (n) -> n + sizeOf(h))

let rbox (h: Rec) =
    RBox(item = h, get = given (n) -> n + Ashes.Text.byteLength(h.label))

let recursive grow (n: Int) (acc: Str) =
    if n == 0
    then acc
    else grow(n - 1)(acc + acc)

let long = grow(1)("0123456789" + Ashes.Text.fromInt(12))

type Box =
    | name: Str
    | run: Int -> Int

type Pair =
    | first: Str
    | inner: Box
    | again: Str

let box h =
    Box(name = h, run = given (n) -> n + Ashes.Text.length(h))

let trimmed h =
    Box(name = Ashes.Text.substring(h)(1)(3), run = given (n) -> n + Ashes.Text.length(h))

let trimmedPair h = Pair(first = "p", inner = trimmed(h), again = h)

let made (n: Int) = grow(1)("ab" + Ashes.Text.fromInt(n))

let used (n: Int) =
    (let s = made(n)
    in
        match lbox([s, "z"]) with
            | b -> b.run(1))

let built (n: Int) =
    (let s = made(n)
    in lbox([s, "z"]))

let wrapped (n: Int) = built(n + 1)

let recursive uses (n: Int) (acc: Int) =
    if n == 0
    then acc
    else uses(n - 1)(acc + used(n))

let recursive keeps (n: Int) acc =
    if n == 0
    then acc
    else
        let s = made(n)
        in
            keeps(n - 1)(lbox([s, "z"]) :: (if n / 2 * 2 == n
            then built(n)
            else wrapped(n)) :: acc)

let recursive total (xs: List(LBox)) (n: Int) =
    match xs with
        | [] -> n
        | b :: rest -> total(rest)(n * 3 / 2 + b.run(1) + sizeOf(b.names))

let recursive pairs (n: Int) acc =
    if n == 0
    then acc
    else pairs(n - 1)(trimmedPair("abcdef" + Ashes.Text.fromInt(n)) :: acc)

let recursive pairText xs (acc: Str) =
    match xs with
        | [] -> acc
        | Pair { first = f, inner = Box { name = m, run = r }, again = a } :: rest ->
            pairText(rest)(acc + f + m + a + Ashes.Text.fromInt(r(1)))

let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)(Ashes.Text.fromInt(n) + "-filler" :: acc)

let top = lbox([long, "z"])

let held = keeps(6)([])

let deep = pairs(3)([])

let churned = churn(1000)([])

let show (n: Int) = Ashes.Text.fromInt(n)

Ashes.IO.print(usedThunk(Unit) + " " + show(top.run(1)) + " " + show(uses(300)(0)) + " " + show(total(held)(0)) + " " + pairText(deep)("") + " " + show(churned))
