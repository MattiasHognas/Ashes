// expect: 20;6;20;10;7;5;6;30;21,11,9;20;18200;1000
// A function binds a list of closures and returns closures that read it: a second one beside an unused
// first, one on each branch, several on one branch and the list itself on another, one made before the
// choice, three with the list itself in a tuple, and a closure over such a closure. The list is
// released once. Each is made with lists of 0 to 3 closures, 100 times each, and the kept ones are
// called after 1,000 further allocations.
let num (n: Int) = Ashes.Text.fromInt(n)

let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)("filler" + num(n) :: acc)

let recursive total (fs: List(Int -> Int)) (acc: Int) =
    match fs with
        | [] -> acc
        | f :: rest -> total(rest)(acc + f(1))

let recursive make (n: Int) =
    if n == 0
    then []
    else
        (given (u: Int) -> u + n) :: make(n - 1)

let unusedFirst (n: Int) =
    (let fs = make(n)
    in
        let _g =
            given (u: Int) -> total(fs)(u)
        in
            [given (u: Int) -> total(fs)(u) * 2])

let eachBranch (n: Int) =
    (let fs = make(n)
    in
        if n % 2 == 0
        then
            [given (u: Int) -> total(fs)(u)]
        else
            [given (u: Int) -> total(fs)(u) * 2])

let mixed (n: Int) =
    (let fs = make(n)
    in
        match n % 3 with
            | 0 ->
                [given (u: Int) -> total(fs)(u)]
            | 1 ->
                [given (u: Int) -> total(fs)(u), given (u: Int) -> total(fs)(u) + 1]
            | _ -> fs)

let beforeAndOn (n: Int) =
    (let fs = make(n)
    in
        let g =
            given (u: Int) -> total(fs)(u)
        in
            if n % 2 == 0
            then [g]
            else
                [g, given (u: Int) -> total(fs)(u) * 2])

let three (n: Int) =
    (let fs = make(n)
    in
        ([given (u: Int) -> total(fs)(u), given (u: Int) -> total(fs)(u) + 1], given (u: Int) -> total(fs)(u) + 2, fs))

let nested (n: Int) =
    (let fs = make(n)
    in
        let g =
            given (u: Int) -> total(fs)(u)
        in
            [given (u: Int) -> g(u) + total(fs)(u)])

let recursive loop (n: Int) (acc: Int) =
    if n == 0
    then acc
    else
        loop(n - 1)(acc + total(unusedFirst(n % 4))(0) + total(eachBranch(n % 4))(0) + total(mixed(n % 4))(0) + total(beforeAndOn(n % 4))(0) + total(nested(n % 4))(0))

let a = unusedFirst(3)

let b = eachBranch(2)

let c = eachBranch(3)

let d = mixed(3)

let e = mixed(1)

let f = mixed(2)

let g = beforeAndOn(2)

let h = beforeAndOn(3)

let i = three(3)

let j = nested(3)

let sum = loop(400)(0)

let noise = churn(1000)([])

let ofThree =
    match i with
        | (x, y, z) ->
            num(total(x)(0)) + "," + num(y(0)) + "," + num(total(z)(0))

Ashes.IO.print(Ashes.Text.join(";")(Ashes.Collection.List.map(given (fs) ->
    0
    |> total(fs)
    |> num)([a, b, c, d, e, f, g, h])) + ";" + ofThree + ";" + num(total(j)(0)) + ";" + num(sum) + ";" + num(noise))
