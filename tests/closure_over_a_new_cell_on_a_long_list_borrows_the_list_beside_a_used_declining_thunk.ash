// expect: used! 14616 1392
// The declining helper is used: called once, its result printed before the rest.
type Item =
    | Item(Str, List(Str))

let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let recursive churn (n: Int) acc =
    match n with
        | 0 -> acc
        | _ -> churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let recursive size (acc: Int) xs =
    match xs with
        | [] -> acc
        | h :: r -> size(acc + Ashes.Text.byteLength(h))(r)

let headOf xs =
    match xs with
        | h :: _ -> h
        | [] -> "none"

let delayFirst (xs: List(Str)) =
    given (k: Int) -> headOf(xs) + Ashes.Text.fromInt(k)

let delayStr (s: Str) =
    given (k: Int) -> s + Ashes.Text.fromInt(k)

let delayItem (item: Item) =
    given (k: Int) ->
        match item with
            | Item(name, xs) -> name + headOf(xs) + Ashes.Text.fromInt(k)

let delayBoth (xs: List(Str)) (ys: List(Str)) =
    given (k: Int) -> headOf(xs) + headOf(ys) + Ashes.Text.fromInt(k)

// One new cell over a list the caller keeps: the closure reads the list through it.
let onTop (big: List(Str)) (n: Int) =
    (let ys = Ashes.Text.fromInt(n) :: big
    in
        let f = delayFirst(ys)
        in (n, f))

let usedAgain (big: List(Str)) (n: Int) =
    (let ys = Ashes.Text.fromInt(n) :: big
    in
        let f = delayFirst(ys)
        in
            (ys
            |> headOf
            |> Ashes.Text.byteLength, f))

let twice (big: List(Str)) (n: Int) =
    (let ys = Ashes.Text.fromInt(n) :: big
    in
        let f = delayFirst(ys)
        in
            let g = delayBoth(ys)(big)
            in (n, [f, g]))

let chosen (big: List(Str)) (n: Int) =
    (let ys = "c" :: big
    in
        let f =
            if n % 2 == 0
            then delayFirst(ys)
            else delayFirst(big)
        in (n, f))

let itself (big: List(Str)) (n: Int) =
    (let ys = Ashes.Text.fromInt(n) :: big
    in
        let f = delayFirst(ys)
        in f)

let ofStr (n: Int) =
    (let s = Ashes.Text.fromInt(n) + "s"
    in
        let f = delayStr(s)
        in (n, f))

let ofItem (big: List(Str)) (n: Int) =
    (let item = Item("i" + Ashes.Text.fromInt(n))(big)
    in
        let f = delayItem(item)
        in (n, f))

let onward (big: List(Str)) (n: Int) =
    (let p = onTop(big)(n)
    in
        match p with
            | (m, f) -> (m + 1, f))

let readPair p =
    match p with
        | (n, f) ->
            n + Ashes.Text.byteLength(f(n))

let recursive readAll fs (acc: Int) =
    match fs with
        | [] -> acc
        | f :: rest ->
            readAll(rest)(acc + Ashes.Text.byteLength(f(3)))

let readMany p =
    match p with
        | (n, fs) -> readAll(fs)(n)

let recursive keep (big: List(Str)) (n: Int) acc =
    if n == 0
    then acc
    else keep(big)(n - 1)(onTop(big)(n) :: onward(big)(n) :: chosen(big)(n) :: ofItem(big)(n) :: ofStr(n) :: acc)

let recursive total ps (acc: Int) =
    match ps with
        | [] -> acc
        | p :: rest -> total(rest)(acc + readPair(p))

let round (big: List(Str)) (n: Int) =
    readPair(onTop(big)(n)) + readPair(usedAgain(big)(n)) + readMany(twice(big)(n)) + readPair(chosen(big)(n)) + readPair(onward(big)(n)) + readPair(ofStr(n)) + readPair(ofItem(big)(n)) + Ashes.Text.byteLength(itself(big)(n)(n))

let recursive go (big: List(Str)) (n: Int) (acc: Int) =
    if n == 0
    then acc
    else go(big)(n - 1)(acc + round(big)(n))

let big = churn(500)([])

Ashes.IO.print(usedThunk(Unit) + " " + Ashes.Text.fromInt(go(big)(60)(0) + total(keep(big)(20)([]))(0)) + " " + Ashes.Text.fromInt(size(0)(big)))
