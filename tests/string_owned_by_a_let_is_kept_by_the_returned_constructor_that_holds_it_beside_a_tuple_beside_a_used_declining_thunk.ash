// expect: used! 3415a! 3466a!+z6 3477a! 3488a! empty 77q4a!4a! 62a!2a! 12193 1v11a!,1v22a!,1v33a!,1v44a!,1v55a!, 1000
// The declining helper is used: called once, its result printed before the rest.
type Held(a) =
    | Held(Str, a)
    | Empty

type Names(a) =
    | Names(List(Str), a)

type Rec(a) =
    | name: Str
    | rest: a

let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let num (n: Int) = Ashes.Text.fromInt(n)

let tagOf (n: Int) =
    if n == 0
    then "none"
    else num(n) + "a!"

let tagsOf (n: Int) = [tagOf(n), "z" + num(n)]

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)("item-" + num(n) :: acc)

let withValue v (n: Int) =
    (let tag = tagOf(n)
    in Held(tag)((v, 1)))

let withList v (n: Int) =
    (let tags = tagsOf(n)
    in Names(tags)((v, n)))

let withRecord v (n: Int) =
    (let tag = tagOf(n)
    in Rec(name = tag, rest = (v, n)))

let sometimes v (n: Int) =
    (let tag = tagOf(n)
    in
        if n % 3 == 0
        then Empty
        else Held(tag)((v, n)))

let twice v (n: Int) =
    (let tag = tagOf(n)
    in Held(tag)((v, tag)))

let constrained (n: Int) =
    (let tag = tagOf(n)
    in
        let pairUp x = (x + x, tag)
        in Held(tag)((pairUp, 1)))

let ofHeld h =
    match h with
        | Held(s, (f, k)) ->
            num(f(33)) + num(k) + s
        | Empty -> "empty"

let ofNames h =
    match h with
        | Names(s, (f, k)) ->
            num(f(33)) + num(k) + Ashes.Text.join("+")(s)

let ofRecord h =
    match h with
        | Rec { name = s, rest = (f, k) } ->
            num(f(33)) + num(k) + s

let ofPlain h =
    match h with
        | Held(s, (v, k)) -> num(k) + v + s
        | Empty -> "empty"

let ofTwice h =
    match h with
        | Held(s, (v, t)) -> num(77) + v + s + t
        | Empty -> "empty"

let ofConstrained (n: Int) h =
    match h with
        | Held(s, (f, k)) ->
            match f(n) with
                | (a, t) -> num(a * k) + s + t
        | Empty -> "empty"

let plus (x: Int) = x + 1

let recursive go (i: Int) (acc: Int) =
    if i == 0
    then acc
    else
        go(i - 1)(acc + Ashes.Text.byteLength(ofHeld(withValue(plus)(i)) + ofNames(withList(plus)(i)) + ofRecord(withRecord(plus)(i)) + ofHeld(sometimes(plus)(i)) + ofTwice(twice("q")(i)) + ofConstrained(i)(constrained(i))))

let recursive keep (i: Int) acc =
    if i == 0
    then acc
    else keep(i - 1)(withValue("v" + num(i))(i) :: acc)

let recursive total xs (acc: Str) =
    match xs with
        | [] -> acc
        | x :: rest -> total(rest)(acc + ofPlain(x) + ",")

let held = keep(5)([])

let noise = churn(1000)([])

let show =
    ofHeld(withValue(plus)(5)) + " " + ofNames(withList(plus)(6)) + " " + ofRecord(withRecord(plus)(7)) + " " + ofHeld(sometimes(plus)(8)) + " " + ofHeld(sometimes(plus)(9)) + " " + ofTwice(twice("q")(4)) + " " + ofConstrained(3)(constrained(2))

Ashes.IO.print(usedThunk(Unit) + " " + show + " " + num(go(200)(0)) + " " + total(held)("") + " " + num(Ashes.Collection.List.length(noise)))
