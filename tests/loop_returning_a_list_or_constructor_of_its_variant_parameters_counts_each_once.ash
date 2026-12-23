// expect: 23 32 22 22;323 232 222 222;323 232 222 222;32;13540000;22 222 32;1000
// A loop returns its variant parameters, each holding a text or a list of texts, in a list, in a list
// naming one of them twice, in a constructor, and one alone: loops of 0, 1, 2 and 100,000 rounds,
// 10,000 loops of three rounds, and results read again after 1,000 further allocations.
let num (n: Int) = Ashes.Text.fromInt(n)

let recursive build (i: Int) (acc: List(Str)) =
    if i <= 0
    then acc
    else build(i - 1)("b" + num(i) :: acc)

type Variant =
    | Leaf(Str)
    | Node(List(Str))

let recursive measure (vs: List(Variant)) (acc: Int) =
    match vs with
        | [] -> acc
        | Leaf(s) :: rest -> measure(rest)(acc * 10 + Ashes.Text.byteLength(s))
        | Node(xs) :: rest -> measure(rest)(acc * 10 + Ashes.Collection.List.length(xs))

let recursive vtwo (n: Int) (older: Variant) (last: Variant) =
    if n == 0
    then [older, last]
    else
        vtwo(n - 1)(last)(if n % 2 == 0
        then
            []
            |> build(n % 5)
            |> Node
        else Leaf("l" + num(n)))

let recursive vthree (n: Int) (older: Variant) (last: Variant) =
    if n == 0
    then [last, older, last]
    else
        vthree(n - 1)(last)(if n % 2 == 0
        then
            []
            |> build(n % 5)
            |> Node
        else Leaf("l" + num(n)))

let recursive vsome (n: Int) (older: Variant) (last: Variant) =
    if n == 0
    then Some([last, older, last])
    else
        vsome(n - 1)(last)(if n % 2 == 0
        then
            []
            |> build(n % 5)
            |> Node
        else Leaf("l" + num(n)))

let unwrap d o =
    match o with
        | Some(x) -> x
        | None -> d

let recursive vone (n: Int) (last: Variant) =
    if n == 0
    then last :: []
    else
        vone(n - 1)(if n % 2 == 0
        then
            []
            |> build(n % 5)
            |> Node
        else Leaf("l" + num(n)))

let leaf (u: Int) = Leaf("a" + num(1))

let node (u: Int) =
    []
    |> build(3)
    |> Node

let ofTwo (n: Int) =
    0
    |> node
    |> vtwo(n)(leaf(0))

let ofThree (n: Int) =
    0
    |> node
    |> vthree(n)(leaf(0))

let ofSome (n: Int) =
    0
    |> node
    |> vsome(n)(leaf(0))
    |> unwrap([])

let value (vs: List(Variant)) = measure(vs)(0)

let line (f: Int -> List(Variant)) =
    num(0
    |> f
    |> value) + " " + num(1
    |> f
    |> value) + " " + num(2
    |> f
    |> value) + " " + num(4
    |> f
    |> value)

let recursive repeat (n: Int) (acc: Int) =
    if n == 0
    then acc
    else
        repeat(n - 1)(acc + value(ofTwo(3)) + value(ofThree(3)) * 2 + value(ofSome(3)) * 4 + value(0
        |> leaf
        |> vone(3)) * 0)

let keptTwo = ofTwo(100000)

let keptThree = ofThree(4)

let keptOne =
    value(0
    |> node
    |> vone(0)) * 10 + value(0
    |> node
    |> vone(1))

let shown = line(ofTwo) + ";" + line(ofThree) + ";" + line(ofSome) + ";" + num(keptOne)

let total = repeat(10000)(0)

let noise =
    []
    |> build(1000)
    |> Ashes.Collection.List.length

Ashes.IO.print(shown + ";" + num(total) + ";" + num(value(keptTwo)) + " " + num(value(keptThree)) + " " + num(keptOne) + ";" + num(noise))
