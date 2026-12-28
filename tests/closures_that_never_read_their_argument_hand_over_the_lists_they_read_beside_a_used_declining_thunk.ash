// expect: used! 2461 2462
// The declining helper is used: called once, its result printed before the rest.
type Held(F) =
    | Held(F, Int)

type Two(F) =
    | One(F)
    | Both(F, F)

let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let recursive churn (n: Int) acc =
    match n with
        | 0 -> acc
        | _ -> churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let recursive join (acc: Str) xs =
    match xs with
        | [] -> acc
        | h :: r -> join(acc + h + ",")(r)

let delay f x =
    given (_u) -> f(x)

let delayList (xs: List(Str)) =
    given (_u) -> join("")(xs)

// The closure's argument is never read, so the pair's type is left open.
let lent (v: Int) =
    (let names = churn(v % 3 + 3)([])
    in (delayList(names), v))

// Hands the owners it received on to its own caller.
let onward (v: Int) =
    (let p = lent(v)
    in
        match p with
            | (f, n) -> (f, n + 1))

let chosen (v: Int) =
    if v % 2 == 0
    then lent(v)
    else onward(v + 1)

let inType (v: Int) =
    (let names = churn(v % 3 + 3)([])
    in
        Held(delayList(names))(v))

let inTwo (v: Int) =
    (let names = churn(v % 3 + 3)([])
    in
        if v % 2 == 0
        then
            names
            |> delayList
            |> One
        else
            names
            |> delay(join("x"))
            |> Both(delayList(names)))

let through make (v: Int) = make(v)

let readPair p =
    match p with
        | (f, _) -> f(0)

let readHeld h =
    match h with
        | Held(f, n) -> f(0) + Ashes.Text.fromInt(n)

let readTwo t =
    match t with
        | One(f) -> f(0)
        | Both(f, g) -> f(0) + g(1)

let recursive keepPairs (n: Int) acc =
    if n == 0
    then acc
    else keepPairs(n - 1)(lent(n) :: onward(n) :: chosen(n) :: acc)

let recursive total read kept (acc: Int) =
    match kept with
        | [] -> acc
        | p :: rest ->
            total(read)(rest)(acc + Ashes.Text.byteLength(read(p)))

let round (n: Int) =
    Ashes.Text.byteLength(readPair(lent(n)) + readPair(onward(n)) + readPair(chosen(n)) + readHeld(inType(n)) + readTwo(inTwo(n)) + readPair(through(lent)(n)))

let recursive go (n: Int) (acc: Int) =
    if n == 0
    then acc
    else go(n - 1)(acc + round(n))

let sum (u: Int) =
    go(40)(u) + total(readPair)(keepPairs(12)([]))(0)

Ashes.IO.print(usedThunk(Unit) + " " + Ashes.Text.fromInt(sum(0)) + " " + Ashes.Text.fromInt(sum(1)))
