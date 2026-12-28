// expect: used! 98305 4915250 491525 786444 98304 98304 1000
// The declining helper is used: called once, its result printed before the rest.
type Box =
    | name: Str
    | run: Int -> Int

let box h =
    Box(name = h, run = given (n) -> n + Ashes.Text.byteLength(h))

let recursive grow (n: Int) (acc: Str) =
    if n == 0
    then acc
    else grow(n - 1)(acc + acc)

let long = grow(13)("0123456789" + Ashes.Text.fromInt(12))

let recursive calls (n: Int) (s: Str) (acc: Int) =
    if n == 0
    then acc
    else
        match box(s) with
            | b -> calls(n - 1)(s)(acc + b.run(1))

let recursive keeps (n: Int) (s: Str) acc =
    if n == 0
    then acc
    else keeps(n - 1)(s)(box(s) :: acc)

let recursive total xs (n: Int) =
    match xs with
        | [] -> n
        | b :: rest -> total(rest)(n + b.run(1))

type Two =
    | a: Str
    | b: Str
    | size: Int -> Int

let two (flag: Bool) h =
    if flag
    then
        Two(a = h, b = h, size = given (n) -> n + Ashes.Text.byteLength(h))
    else
        Two(a = "none", b = h, size = given (n) -> n)

let recursive twos (n: Int) (s: Str) acc =
    if n == 0
    then acc
    else twos(n - 1)(s)(two(n / 2 * 2 == n)(s) :: acc)

let recursive twoTotal xs (n: Int) =
    match xs with
        | [] -> n
        | t :: rest -> twoTotal(rest)(n + t.size(1) + Ashes.Text.byteLength(t.a) + Ashes.Text.byteLength(t.b))

let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)(Ashes.Text.fromInt(n) + "-filler" :: acc)

let once = box(long)

let held = keeps(5)(long)([])

let pairs = twos(4)(long)([])

let churned = churn(1000)([])

let show (n: Int) = Ashes.Text.fromInt(n)

Ashes.IO.print(usedThunk(Unit) + " " + show(once.run(1)) + " " + show(calls(50)(long)(0)) + " " + show(total(held)(0)) + " " + show(twoTotal(pairs)(0)) + " " + show(Ashes.Text.byteLength(once.name)) + " " + show(Ashes.Text.byteLength(long)) + " " + show(churned))
