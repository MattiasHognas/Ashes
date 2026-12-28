// expect: 5 4,4j 3n 1,1j | 2t:2 | 2t:2 3n | 7,7j | 7,7j | 7=7,7j 3=3n | 7+7j | 17=0 11=1 5=2 | 0,2,4,3241 | 2t:2 3n 1000
// A loop pops a value off a stack and pushes this step's value, or only pushes or pops. The values
// are of a type with several constructors, over strings, lists, and in `Op` a function. The stack
// is counted, so the back edge releases the one before, and the cell pushed onto it only borrows
// the value the step made. A popped value is handed to another parameter, returned, stored in
// a pair, and taken apart, its list outliving the stack. Runs of zero, one, two and a thousand steps;
// the results and a stack the caller still holds are read after a thousand further allocations.
type Val =
    | Name(Str)
    | Jobs(List(Str))
    | Two(Str, List(Str))

type Op =
    | Text(Str)
    | Run(Int -> Int, List(Int))

let num (n: Int) = Ashes.Text.fromInt(n)

// A list holds two closures of the type `Run` stores, made by a helper over a function; one is called
// first.
let thunk f x =
    given (k: Int) -> f(x) + k

let storedThunks =
    [thunk(given (s: Str) -> Ashes.Text.byteLength(s))("used"), thunk(given (s: Str) -> Ashes.Text.byteLength(s))("kept")]

let shownThunk =
    match storedThunks with
        | t :: _ ->
            Ashes.IO.write(num(t(1)) + " ")
        | [] -> Ashes.IO.write("none ")

let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then acc
    else churn(n - 1)("junk" + num(n) :: acc)

let make (v: Int) =
    if v % 3 == 0
    then Name(num(v) + "n")
    else
        if v % 3 == 1
        then Jobs([num(v), num(v) + "j"])
        else Two(num(v) + "t")([num(v)])

let show (a: Val) =
    match a with
        | Name(s) -> s
        | Jobs(js) -> Ashes.Text.join(",")(js)
        | Two(s, js) -> s + ":" + Ashes.Text.join(",")(js)

let recursive replaced (i: Int) (n: Int) acc =
    if i == n
    then acc
    else
        let x = make(i)
        in
            if i % 2 == 0
            then replaced(i + 1)(n)(x :: acc)
            else
                match acc with
                    | [] -> replaced(i + 1)(n)(acc)
                    | _ :: rest -> replaced(i + 1)(n)(x :: rest)

let recursive popped (i: Int) (n: Int) (acc: List(Val)) =
    if i == n
    then acc
    else
        let x = make(i)
        in
            match acc with
                | _ :: rest when i % 3 == 1 -> popped(i + 1)(n)(rest)
                | _ -> popped(i + 1)(n)(x :: acc)

let recursive latest (i: Int) (n: Int) acc best =
    if i == n
    then best
    else
        let x = make(i)
        in
            match acc with
                | h :: rest ->
                    if i % 4 == 0
                    then latest(i + 1)(n)(rest)(h)
                    else latest(i + 1)(n)(x :: rest)(best)
                | [] -> latest(i + 1)(n)(x :: acc)(best)

let recursive found (i: Int) (n: Int) acc =
    if i == n
    then Name("none")
    else
        let x = make(i)
        in
            match acc with
                | h :: rest ->
                    if i == 8
                    then h
                    else found(i + 1)(n)(x :: rest)
                | [] -> found(i + 1)(n)(x :: acc)

let recursive paired (i: Int) (n: Int) acc out =
    if i == n
    then out
    else
        let x = make(i)
        in
            match acc with
                | h :: rest ->
                    if i % 4 == 0
                    then paired(i + 1)(n)(rest)((i - 1, h) :: out)
                    else paired(i + 1)(n)(x :: rest)(out)
                | [] -> paired(i + 1)(n)(x :: acc)(out)

let recursive inner (i: Int) (n: Int) acc =
    (let x = make(i)
    in
        match acc with
            | Jobs(js) :: rest ->
                if i >= n
                then js
                else inner(i + 1)(n)(x :: rest)
            | _ :: rest -> inner(i + 1)(n)(x :: rest)
            | [] -> inner(i + 1)(n)(x :: acc))

let recursive ops (i: Int) (n: Int) acc =
    if i == n
    then acc
    else
        let owned = [i, i + 1]
        in
            let x =
                if i % 3 == 1
                then
                    i
                    |> num
                    |> Text
                else
                    Run(given (k: Int) -> k + i)(owned)
            in
                if i % 3 == 0
                then ops(i + 1)(n)(x :: acc)
                else
                    match acc with
                        | [] -> ops(i + 1)(n)(acc)
                        | _ :: rest -> ops(i + 1)(n)(x :: rest)

let recursive listed (n: Int) (xs: List(Op)) (s: Str) =
    match xs with
        | [] -> s
        | Text(t) :: rest -> listed(n)(rest)(s + t + " ")
        | Run(f, ns) :: rest ->
            match ns with
                | first :: _ -> listed(n)(rest)(s + num(f(1) + first - n) + "=" + num(n + 3 - Ashes.Collection.List.length(rest) - 1) + " ")
                | [] -> listed(n)(rest)(s)

let showAll (xs: List(Val)) =
    xs
    |> Ashes.Collection.List.map(show)
    |> Ashes.Text.join(" ")

let recursive size (xs: List(Val)) (acc: Int) =
    match xs with
        | [] -> acc
        | x :: rest ->
            size(rest)(acc + Ashes.Text.byteLength(show(x)))

let four f =
    num(f(0)) + "," + num(f(1)) + "," + num(f(2)) + "," + num(f(1000))

let shared = [make(2), make(3)]

let a = replaced(0)(5)([])

let b = popped(2)(5)([])

let c = popped(0)(2)(shared)

let d = latest(1)(9)([])(Name("p"))

let e = found(1)(20)([])

let f = paired(1)(9)([])([])

let g = inner(1)(7)([])

let h = ops(0)(9)([])

let noise =
    []
    |> churn(1000)
    |> Ashes.Collection.List.length

let pairs =
    f
    |> Ashes.Collection.List.map(given (p) ->
        match p with
            | (n, x) -> num(n) + "=" + show(x))
    |> Ashes.Text.join(" ")

Ashes.IO.print(showAll(a) + " | " + showAll(b) + " | " + showAll(c) + " | " + show(d) + " | " + show(e) + " | " + pairs + " | " + Ashes.Text.join("+")(g) + " | " + listed(0)(h)("") + "| " + four(given (n) ->
    size(replaced(0)(n)([]))(0)) + " | " + showAll(shared) + " " + num(noise))
