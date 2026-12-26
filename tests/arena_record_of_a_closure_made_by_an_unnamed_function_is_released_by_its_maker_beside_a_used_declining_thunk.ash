// expect: used! 1589
// The declining helper is used: called once, its result printed before the rest.
type LBox =
    | names: List(Str)
    | run: Int -> Str

let sizeOf (xs: List(Str)) =
    match xs with
        | [] -> 0
        | x :: _ -> Ashes.Text.byteLength(x)

let firstOf (xs: List(Str)) =
    match xs with
        | [] -> ""
        | x :: _ -> x

let lbox (h: List(Str)) =
    LBox(names = h, run = given (n) -> firstOf(h))

let recursive grow (n: Int) (acc: Str) =
    if n == 0
    then acc
    else grow(n - 1)(acc + acc)

let made (n: Int) = grow(1)("ab" + Ashes.Text.fromInt(n))

let built (n: Int) =
    (let s = made(n)
    in lbox([s, "z"]))

let plain (n: Int) =
    LBox(names = ["lit"], run = given (k) -> Ashes.Text.fromInt(k + n))

let apply (f: Int -> LBox) (n: Int) = f(n)

let recursive uses (f: Int -> LBox) (g: Int -> LBox) (n: Int) (acc: Int) =
    if n == 0
    then acc
    else
        match apply(f)(n) with
            | b ->
                uses(g)(f)(n - 1)(acc + Ashes.Text.byteLength(b.run(1)))

type Box =
    | name: Str
    | go: Int -> Int

type Pair2 =
    | first: Str
    | inner: Box
    | again: Str

let trimmed (h: Str) =
    Box(name = Ashes.Text.substring(h)(1)(3), go = given (n) -> n + Ashes.Text.length(h))

let trimmedPair (h: Str) = Pair2(first = "p", inner = trimmed(h), again = h)

let other (h: Str) =
    Pair2(first = h, inner = Box(name = "k", go = given (n) -> n), again = "q")

let recursive viaClosure (f: Str -> Pair2) (g: Str -> Pair2) (n: Int) acc =
    if n == 0
    then acc
    else viaClosure(g)(f)(n - 1)(f("abcdef" + Ashes.Text.fromInt(n)) :: acc)

let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let recursive sizes (xs: List(Pair2)) (n: Int) =
    match xs with
        | [] -> n
        | Pair2 { first = a, inner = Box { name = m, go = r }, again = c } :: rest -> sizes(rest)(n + r(1) + Ashes.Text.byteLength(a + m + c))

Ashes.IO.print(usedThunk(Unit) + " " + Ashes.Text.fromInt(sizes(viaClosure(trimmedPair)(other)(100)([]))(0)))
