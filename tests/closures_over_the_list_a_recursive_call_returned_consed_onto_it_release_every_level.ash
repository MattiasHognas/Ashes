// expect: 0 1 1 2 7;0 1 3 15;0 3 9 120;500000;15 7;1000
// Each level of a recursive function binds the list its own call returned and conses a closure that
// reads the whole list onto it: on every level, on two of three, and two closures at a time. Lists of
// 0, 1, 2 and more closures are called once they are made, 100,000 lists of two are made and dropped,
// and two kept ones are called after 1,000 further allocations.
let num (n: Int) = Ashes.Text.fromInt(n)

let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)("filler" + num(n) :: acc)

let recursive len (fs: List(Int -> Int)) (acc: Int) =
    match fs with
        | [] -> acc
        | _ :: rest -> len(rest)(acc + 1)

let recursive total (fs: List(Int -> Int)) (acc: Int) =
    match fs with
        | [] -> acc
        | f :: rest -> total(rest)(acc + f(1))

let recursive every (n: Int) =
    if n == 0
    then []
    else
        let rest = every(n - 1)
        in
            (given (u: Int) -> len(rest)(u)) :: rest

let recursive some (n: Int) =
    if n == 0
    then []
    else
        let rest = some(n - 1)
        in
            if n % 3 == 2
            then rest
            else
                (given (u: Int) -> len(rest)(u)) :: rest

let recursive pairs (n: Int) =
    if n == 0
    then []
    else
        let rest = pairs(n - 1)
        in
            (given (u: Int) -> len(rest)(u)) :: (given (u: Int) -> len(rest)(u) + 1) :: rest

let recursive repeat (n: Int) (acc: Int) =
    if n == 0
    then acc
    else
        repeat(n - 1)(acc + total(every(2))(0) + len(some(3))(0))

let keptEvery = every(5)

let keptSome = some(6)

let ofSome =
    num(total(some(0))(0)) + " " + num(total(some(1))(0)) + " " + num(total(some(2))(0)) + " " + num(total(some(3))(0) - 1) + " " + num(total(some(5))(0) + 1)

let ofEvery =
    num(total(every(0))(0)) + " " + num(total(every(1))(0)) + " " + num(total(every(2))(0)) + " " + num(total(every(5))(0))

let ofPairs =
    num(total(pairs(0))(0)) + " " + num(total(pairs(1))(0)) + " " + num(total(pairs(2))(0) - 1) + " " + num(total(pairs(5))(0) + 65)

let repeated = repeat(100000)(0)

let noise = churn(1000)([])

Ashes.IO.print(ofSome + ";" + ofEvery + ";" + ofPairs + ";" + num(repeated) + ";" + num(total(keptEvery)(0)) + " " + num(total(keptSome)(0) - 3) + ";" + num(noise))
