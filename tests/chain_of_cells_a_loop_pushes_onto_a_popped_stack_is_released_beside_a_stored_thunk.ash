// expect: used!0 5t:5 4,4j 1,1j 0n | 5t:5 6n 5t:5 3n | s5 s4 s1 s0 | a0 a1 a2 a3 a4 b4 b3 b2 b1 b0 | 5t:5 4,4j | 0,2,6,2594 | 2t:2 3n 1000
// A loop pops a value off a stack and pushes two or three cells at once: this step's value over the
// popped one, two values made on the spot, strings, lists of names, and a chain in one branch of a
// choice. The back edge copies every cell of the chain, so each of them only borrows its
// value; the cells below the first kept a reference that nothing released, and such a stack was left
// uncounted. Runs of zero, one, two and a thousand steps; the results and a stack the caller still
// holds are read after a thousand further allocations.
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

let recursive kept (i: Int) (n: Int) acc =
    if i == n
    then acc
    else
        let x = make(i)
        in
            match acc with
                | h :: rest ->
                    if i % 3 == 0
                    then kept(i + 1)(n)(rest)
                    else kept(i + 1)(n)(x :: h :: rest)
                | [] -> kept(i + 1)(n)(x :: acc)

let recursive fresh (i: Int) (n: Int) (acc: List(Val)) =
    if i == n
    then acc
    else
        match acc with
            | _ :: rest -> fresh(i + 1)(n)(make(i) :: make(i + 1) :: rest)
            | [] -> fresh(i + 1)(n)(make(i) :: make(i + 1) :: acc)

let recursive strings (i: Int) (n: Int) (acc: List(Str)) =
    if i == n
    then acc
    else
        let x = "s" + num(i)
        in
            match acc with
                | h :: rest ->
                    if i % 3 == 0
                    then strings(i + 1)(n)(rest)
                    else strings(i + 1)(n)(x :: h :: rest)
                | [] -> strings(i + 1)(n)(x :: acc)

let recursive names (work: List(List(Str))) (out: List(Str)) (n: Int) =
    match work with
        | [] -> out
        | (first :: more) :: rest -> names(more :: rest)(first :: out)(n)
        | [] :: rest ->
            if n == 5
            then names(rest)(out)(n)
            else names(["b" + num(n)] :: ["a" + num(n)] :: rest)(out)(n + 1)

let recursive chosen (i: Int) (n: Int) acc =
    if i == n
    then acc
    else
        let x = make(i)
        in
            match acc with
                | h :: rest ->
                    chosen(i + 1)(n)(if i % 3 == 2
                    then x :: h :: rest
                    else
                        if i % 3 == 0
                        then rest
                        else x :: rest)
                | [] -> chosen(i + 1)(n)(x :: acc)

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

let a = kept(0)(6)([])

let b = fresh(4)(6)(shared)

let c = strings(0)(6)([])

let e = names([[]])([])(0)

let f = chosen(1)(6)([])

let noise =
    []
    |> churn(1000)
    |> Ashes.Collection.List.length

Ashes.IO.print(showAll(a) + " | " + showAll(b) + " | " + Ashes.Text.join(" ")(c) + " | " + Ashes.Text.join(" ")(e) + " | " + showAll(f) + " | " + four(given (n) ->
    size(kept(0)(n)([]))(0)) + " | " + showAll(shared) + " " + num(noise))
