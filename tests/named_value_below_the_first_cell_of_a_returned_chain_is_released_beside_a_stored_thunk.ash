// expect: used!0 q 1t:1 q 2,2j | q 2,2j q 1t:1 3t:3 q | q 2,2j 3t:3 2,2j | q 4,4j q q 1t:1 | 3t:3 4,4j 3t:3 1t:1 2,2j 1t:1 | q 3t:3 2,2j 1t:1 0,0j q 2,2j | 3t,3 3t:3 1t,1 | 0=q 5=5t:5 4=4,4j | q 1t:1 | 0,5,10,8786 | 1t:1 2,2j 1t:1 1000
// A function returns two or three cells of a list, and a cell below the first holds a value a let or
// a pattern named. The cells are arena cells. Written out below the first, such a cell took a
// reference to the value that nothing released, one value at every call. Below a choice, or in a
// list written out as the tail, it took none, and the let released the value it still held:
// `Name("q") :: [b]` alone ended the program. The chains are built outside a loop, at a loop's
// exit, over the parts of another value in the chain, in pairs and in a tuple. Zero, one, two
// and a thousand calls; the lists are read after a thousand further allocations, one of them also
// a part of a later chain.
type Val =
    | Name(Str)
    | Jobs(List(Str))
    | Two(Str, List(Str))

let num (n: Int) = Ashes.Text.fromInt(n)

// A list holds two closures a helper made over a function; one is called first.
let thunk f x =
    given (u: Int) -> f(x) + num(u)

let storedThunks =
    [thunk(given (s: Str) -> s + "!")("used"), thunk(given (s: Str) -> s + "?")("kept")]

let shownThunk =
    match storedThunks with
        | t :: _ -> Ashes.IO.write(t(0) + " ")
        | [] -> Ashes.IO.write("none ")

let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then acc
    else churn(n - 1)("junk" + num(n) :: acc)

let make (v: Int) =
    if v % 2 == 0
    then Jobs([num(v), num(v) + "j"])
    else Two(num(v) + "t")([num(v)])

let show (a: Val) =
    match a with
        | Name(s) -> s
        | Jobs(js) -> Ashes.Text.join(",")(js)
        | Two(s, js) -> s + ":" + Ashes.Text.join(",")(js)

let named (n: Int) (acc: List(Val)) =
    (let x = make(n)
    in Name("q") :: x :: acc)

let chosen (n: Int) (acc: List(Val)) =
    (let b = make(n)
    in
        Name("q") :: (if n == 0
        then acc
        else b :: acc))

let literal (n: Int) =
    (let b = make(n)
    in Name("q") :: [b, make(n + 1), b])

let matched (n: Int) (acc: List(Val)) =
    (let b = make(n)
    in
        Name("q") :: (match acc with
            | [] -> [b]
            | h :: _ -> h :: b :: []))

let twice (n: Int) (acc: List(Val)) =
    (let x = make(n)
    in
        let y = make(n + 1)
        in x :: y :: x :: acc)

let recursive exit (i: Int) (n: Int) (acc: List(Val)) =
    (let x = make(i)
    in
        if i == n
        then
            Name("q") :: (if i == 3
            then x :: acc
            else [x])
        else exit(i + 1)(n)(x :: acc))

let recursive parts (i: Int) (n: Int) (acc: List(Val)) =
    if i == n
    then acc
    else
        let x = make(i)
        in
            match x with
                | Two(s, js) ->
                    let z = Jobs(s :: js)
                    in
                        if i > 2
                        then z :: x :: acc
                        else parts(i + 1)(n)(z :: acc)
                | _ -> parts(i + 1)(n)(acc)

let pairs (n: Int) (acc: List((Int, Val))) =
    match ((n, make(n)), (n - 1, make(n - 1))) with
        | (x, y) -> (0, Name("q")) :: x :: y :: acc

let beside (n: Int) (acc: List(Val)) =
    (let x = make(n)
    in (Name("q") :: x :: acc, n))

let showAll (xs: List(Val)) =
    xs
    |> Ashes.Collection.List.map(show)
    |> Ashes.Text.join(" ")

let showPair p =
    match p with
        | (n, x) -> num(n) + "=" + show(x)

let recursive size (n: Int) (acc: Int) =
    if n == 0
    then acc
    else
        size(n - 1)(acc + Ashes.Text.byteLength([]
        |> named(n)
        |> Ashes.Collection.List.map(show)
        |> Ashes.Text.join("")))

let four f =
    num(f(0)) + "," + num(f(1)) + "," + num(f(2)) + "," + num(f(1000))

let a =
    []
    |> named(2)
    |> named(1)

let b =
    [make(3)]
    |> chosen(1)
    |> chosen(2)

let c = literal(2)

let d = matched(4)([])

let e = matched(1)(d)

let f = twice(1)([])

let g = twice(3)(f)

let h = exit(0)(3)([])

let i = exit(0)(2)([])

let j = parts(0)(7)([])

let k = pairs(5)([])

let l =
    match beside(1)([]) with
        | (xs, _) -> xs

let m = chosen(0)([])

let noise =
    []
    |> churn(1000)
    |> Ashes.Collection.List.length

Ashes.IO.print(showAll(a) + " | " + showAll(b) + " " + showAll(m) + " | " + showAll(c) + " | " + showAll(d) + " " + showAll(e) + " | " + showAll(g) + " | " + showAll(h) + " " + showAll(i) + " | " + showAll(j) + " | " + Ashes.Text.join(" ")(Ashes.Collection.List.map(showPair)(k)) + " | " + showAll(l) + " | " + four(given (n) -> size(n)(0)) + " | " + showAll(f) + " " + num(noise))
