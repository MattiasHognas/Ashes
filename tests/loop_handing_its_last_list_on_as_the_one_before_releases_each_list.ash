// expect: 12 21 21 21;212 121 121 121;1234 2341 3412 4123;12 21 12 21;b1 b1 b1;21 21 31;31 31 31;13 3 3;1760000;1234 b1 1;1000
// A loop hands one list parameter on as another while a call builds the next: the last two, one of them
// named twice, three turned round, two swapped, one list given to both, a head and a tail returned, and
// lists of numbers and of lists. 0, 1, 2 and 100,000 rounds, 10,000 loops of three rounds, and
// arguments, results and parts read again after 1,000 further allocations.
let num (n: Int) = Ashes.Text.fromInt(n)

let recursive build (i: Int) (acc: List(Str)) =
    if i <= 0
    then acc
    else build(i - 1)("b" + num(i) :: acc)

let recursive ints (i: Int) (acc: List(Int)) =
    if i <= 0
    then acc
    else ints(i - 1)(i :: acc)

let recursive nested (i: Int) (acc: List(List(Str))) =
    if i <= 0
    then acc
    else nested(i - 1)(build(i)([]) :: acc)

let len xs = Ashes.Collection.List.length(xs)

let recursive digits (xss: List(List(Str))) (acc: Int) =
    match xss with
        | [] -> acc
        | xs :: rest -> digits(rest)(acc * 10 + len(xs))

let recursive sum (xs: List(Int)) (acc: Int) =
    match xs with
        | [] -> acc
        | x :: rest -> sum(rest)(acc + x)

let recursive two (n: Int) (older: List(Str)) (last: List(Str)) =
    if n == 0
    then [older, last]
    else
        []
        |> build(n % 4)
        |> two(n - 1)(last)

let recursive three (n: Int) (older: List(Str)) (last: List(Str)) =
    if n == 0
    then Some([last, older, last])
    else
        []
        |> build(n % 4)
        |> three(n - 1)(last)

let recursive turned (n: Int) (a: List(Str)) (b: List(Str)) (c: List(Str)) (d: List(Str)) =
    if n == 0
    then [a, b, c, d]
    else
        if n > 1000000
        then
            []
            |> build(1)
            |> turned(n - 1)(b)(c)(d)
        else turned(n - 1)(b)(c)(d)(a)

let recursive swapped (n: Int) (a: List(Str)) (b: List(Str)) =
    if n == 0
    then [a, b]
    else
        if n > 1000000
        then
            []
            |> build(n % 4)
            |> swapped(n - 1)(b)
        else swapped(n - 1)(b)(a)

let recursive both (n: Int) (a: List(Str)) (b: List(Str)) =
    if n == 0
    then [a, b]
    else
        if n % 2 == 0
        then both(n - 1)(b)(b)
        else
            []
            |> build(n % 4)
            |> both(n - 1)(b)

let recursive head (n: Int) (older: List(Str)) (last: List(Str)) =
    if n == 0
    then
        match older with
            | x :: _ -> x
            | [] -> "none"
    else
        []
        |> build(n % 4 + 1)
        |> head(n - 1)(last)

let recursive tail (n: Int) (older: List(Str)) (last: List(Str)) =
    if n == 0
    then
        match last with
            | _ :: rest -> rest
            | [] -> older
    else
        []
        |> build(n % 4 + 1)
        |> tail(n - 1)(last)

let recursive counts (n: Int) (older: List(Int)) (last: List(Int)) =
    if n == 0
    then sum(older)(0) * 10 + sum(last)(0)
    else
        []
        |> ints(n % 4)
        |> counts(n - 1)(last)

let recursive lists (n: Int) (older: List(List(Str))) (last: List(List(Str))) =
    if n == 0
    then [len(older), digits(last)(0)]
    else
        []
        |> nested(n % 4)
        |> lists(n - 1)(last)

let unwrap o =
    match o with
        | Some(x) -> x
        | None -> []

let one = build(1)([])

let pair = build(2)([])

let ofTwo (n: Int) =
    digits(two(n)(one)(pair))(0)

let ofThree (n: Int) =
    digits(pair
    |> three(n)(one)
    |> unwrap)(0)

let ofTurned (n: Int) =
    digits([]
    |> build(4)
    |> turned(n)(one)(pair)(build(3)([])))(0)

let ofSwapped (n: Int) =
    digits(swapped(n)(one)(pair))(0)

let ofBoth (n: Int) =
    digits(both(n)(pair)(pair))(0)

let row (f: Int -> Int) =
    num(f(0)) + " " + num(f(1)) + " " + num(f(2)) + " " + num(f(3))

let ofLists (n: Int) =
    sum([]
    |> nested(2)
    |> lists(n)(nested(1)([])))(0)

let recursive repeat (n: Int) (acc: Int) =
    if n == 0
    then acc
    else
        repeat(n - 1)(acc + ofTwo(3) + ofThree(3) + ofBoth(3) + len(tail(3)(one)(pair)) + Ashes.Text.byteLength(head(3)(one)(pair)))

let keptHead = head(100000)(one)(pair)

let keptTail = tail(100001)(one)(pair)

let first = row(ofTwo) + ";" + row(ofThree) + ";" + row(ofTurned) + ";" + row(ofSwapped)

let second = head(0)(one)(pair) + " " + head(1)(one)(pair) + " " + keptHead

let third =
    num(ofBoth(1)) + " " + num(ofBoth(2)) + " " + num(ofBoth(3))

let total = repeat(10000)(0)

let noise =
    []
    |> build(1000)
    |> len

Ashes.IO.print(first + ";" + second + ";" + third + ";" + num([]
|> ints(2)
|> counts(1)(ints(1)([]))) + " " + num(counts(2)([])([])) + " " + num(counts(100000)([])([])) + ";" + num(ofLists(0)) + " " + num(ofLists(1)) + " " + num(ofLists(100000)) + ";" + num(total) + ";" + num(ofTurned(100000)) + " " + keptHead + " " + num(len(keptTail)) + ";" + num(noise))
