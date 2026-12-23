// expect: 0,0,0,0,1000;6,8,9,6,1000;12,16,18,12,1000;1377790,1577790,1677795,1377790,1000
// A function binds a string with a let and returns a constructor holding it beside a tuple. Loops
// keep such results in lists: built directly, through a function choosing among makers (the string
// stored twice, two let-bound strings), and of a type with one constructor. Every list is read
// after 1,000 further allocations, and nothing stays allocated.
type Held(a) =
    | Held(Str, a)
    | Empty

type One(a) =
    | One(Str, a)

let num (n: Int) = Ashes.Text.fromInt(n)

let tagOf (n: Int) =
    if n == 0
    then "none"
    else num(n) + "a!"

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)("item-" + num(n) :: acc)

let withValue v (n: Int) =
    (let tag = tagOf(n)
    in Held(tag)((v, 1)))

let withTwice (n: Int) =
    (let tag = tagOf(n)
    in Held(tag)((tag, 2)))

let withTwo (n: Int) =
    (let tag = tagOf(n)
    in
        let more = tagOf(n + 1)
        in Held(tag)((more, 3)))

let withOne v (n: Int) =
    (let tag = tagOf(n)
    in One(tag)((v, 1)))

let make (k: Int) (i: Int) =
    if k == 1
    then withTwice(i)
    else withTwo(i)

let sizeOf h =
    match h with
        | Held(s, (v, k)) -> Ashes.Text.length(s) + Ashes.Text.length(v) + k
        | Empty -> 0

let sizeOfOne h =
    match h with
        | One(s, (v, k)) -> Ashes.Text.length(s) + Ashes.Text.length(v) + k

let recursive keepValue (i: Int) acc =
    if i == 0
    then acc
    else keepValue(i - 1)(withValue("v" + num(i))(i) :: acc)

let recursive keepMade (k: Int) (i: Int) acc =
    if i == 0
    then acc
    else keepMade(k)(i - 1)(make(k)(i) :: acc)

let recursive keepOne (i: Int) acc =
    if i == 0
    then acc
    else keepOne(i - 1)(withOne("v" + num(i))(i) :: acc)

let recursive total xs (acc: Int) =
    match xs with
        | [] -> acc
        | x :: rest -> total(rest)(acc + sizeOf(x))

let recursive totalOne xs (acc: Int) =
    match xs with
        | [] -> acc
        | x :: rest -> totalOne(rest)(acc + sizeOfOne(x))

let row (n: Int) =
    (let values = keepValue(n)([])
    in
        let twice = keepMade(1)(n)([])
        in
            let two = keepMade(2)(n)([])
            in
                let ones = keepOne(n)([])
                in
                    let noise = churn(1000)([])
                    in
                        num(total(values)(0)) + "," + num(total(twice)(0)) + "," + num(total(two)(0)) + "," + num(totalOne(ones)(0)) + "," + num(Ashes.Collection.List.length(noise)))

Ashes.IO.print(row(0) + ";" + row(1) + ";" + row(2) + ";" + row(100000))
