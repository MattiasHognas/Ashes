// expect: 200 0 | 101 303 | 6 | 12 | 5151 | 303 | 349 | 150 | 6 | 30 | 900000 1000 | 300 201
// Curried recursive functions that read an owned string of their scope and pass a string or a list
// made for the call before their last argument. The call goes to the running stage over an
// environment with the new value in it, and the frame that made the value owns it: released behind
// the call when the result is a number, and kept until the frame returns when the result may
// hold it. The value returned from the deepest level and read by every caller, joined at every
// level, captured by the closure returned, handed on unchanged, picked by a condition, let-bound and
// read after the call, two at once, lists of numbers and of strings, a byte buffer, a big integer, and
// results read after further
// allocations.
let make (n: Int) = Ashes.Text.fromInt(n) + "ab"

let base = make(7)

let recursive counted (s: Str) (n: Int) =
    if n <= Ashes.Text.byteLength(base) - 3
    then Ashes.Text.byteLength(s)
    else counted(s + "z")(n - 1) + 1

let recursive deepest (s: Str) (n: Int) =
    if n <= Ashes.Text.byteLength(base) - 3
    then s + "!"
    else
        let r = deepest(s + "z")(n - 1)
        in
            if Ashes.Text.byteLength(r) > 2
            then r
            else s

let recursive returned (s: Str) (n: Int) =
    if n <= Ashes.Text.byteLength(base) - 3
    then s
    else
        match returned(s + "ab")(n - 1) with
            | r -> r

let recursive joined (s: Str) (n: Int) =
    if n <= Ashes.Text.byteLength(base) - 3
    then s
    else joined(s + "z")(n - 1) + s

let recursive maker (s: Str) (n: Int) =
    if n <= Ashes.Text.byteLength(base) - 3
    then
        given (y: Int) -> y + Ashes.Text.byteLength(s)
    else
        let f = maker(s + "z")(n - 1)
        in
            given (y: Int) -> f(y) + Ashes.Text.byteLength(s)

let recursive picked (s: Str) (n: Int) =
    if n <= Ashes.Text.byteLength(base) - 3
    then Ashes.Text.byteLength(s)
    else
        picked(if n % 2 == 0
        then s
        else s + "z")(n - 1) + 1

let recursive lent (s: Str) (n: Int) =
    if n <= Ashes.Text.byteLength(base) - 3
    then 0
    else
        let t = s + "z"
        in lent(t)(n - 1) + Ashes.Text.byteLength(t)

let recursive both (s: Str) (t: Str) (n: Int) =
    if n <= Ashes.Text.byteLength(base) - 3
    then Ashes.Text.byteLength(s + t)
    else both(t + "z")(s + "w")(n - 1) + 1

let recursive numbers xs (n: Int) =
    if n <= Ashes.Text.byteLength(base) - 3
    then
        match xs with
            | [] -> 0
            | x :: _ -> x + Ashes.Collection.List.length(xs)
    else numbers(n :: xs)(n - 1) + 1

let recursive words (xs: List(Str)) (n: Int) =
    if n <= Ashes.Text.byteLength(base) - 3
    then xs
    else words(Ashes.Text.fromInt(n) :: xs)(n - 1)

let recursive listOf (xs: List(Str)) (n: Int) =
    if n <= Ashes.Text.byteLength(base) - 3
    then xs
    else
        match listOf(make(n) :: xs)(n - 1) with
            | [] -> xs
            | r -> r

let recursive buffered (b: Bytes) (n: Int) =
    if n <= Ashes.Text.byteLength(base) - 3
    then Ashes.Byte.length(b)
    else
        buffered("zz"
        |> Ashes.Byte.fromText
        |> Ashes.Byte.append(b))(n - 1) + 1

let recursive scaled (b: BigInt) (n: Int) =
    if n <= Ashes.Text.byteLength(base) - 3
    then
        b
        |> Ashes.Text.fromBigInt
        |> Ashes.Text.byteLength
    else scaled(b * 10N)(n - 1) + 1

let recursive upTo (n: Int) acc =
    if n <= 0
    then acc
    else upTo(n - 1)(n :: acc)

let recursive bytes (xs: List(Str)) (acc: Int) =
    match xs with
        | [] -> acc
        | x :: rest -> bytes(rest)(acc + Ashes.Text.byteLength(x))

let recursive rounds (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else
        rounds(i - 1)(acc + counted("q")(2) + Ashes.Text.byteLength(returned("")(2)))

let kept = returned("")(3)

let f = maker("")(2)

let held = listOf([])(10)

let later =
    []
    |> upTo(1000)
    |> Ashes.Collection.List.length

let show n = Ashes.Text.fromInt(n)

let size (s: Str) =
    s
    |> Ashes.Text.byteLength
    |> show

Ashes.IO.print(show(counted("")(100)) + " " + show(counted("")(0)) + " | " + size(deepest("")(100)) + " " + show(Ashes.Text.byteLength(joined("")(2)) * 101) + " | " + size(kept) + " | " + show(f(3) + f(3)) + " | " + show(lent("")(101)) + " | " + show(both("a")("bc")(100)) + " | " + show(numbers([])(100) + numbers([])(50) - 1 + 48) + " | " + show(picked("")(100)) + " | " + show(bytes(words([])(6))(0)) + " | " + show(bytes(held)(0) - 1) + " | " + show(rounds(100000)(0)) + " " + show(later) + " | " + show(buffered(Ashes.Byte.fromText(""))(100)) + " " + show(scaled(1N)(100)))
