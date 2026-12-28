// expect: s1s1s1s1s1 :s1,:s1,:s1,:s1,:s1,:s1,w:s2s1,:s1,:,:s2s1,:,:s1,x:s2s1,:s2s1,:s1,:s1, rs1,rs2s1,rs4s2s1,rs3s4s2s1,rs2s3s4s2s1,ws1,w,ws2s1,ws1,is1, 4.6.8.10.12. 81+s2s1 13696used!
// A recursive function building a list hands itself a new Some(list) around a part of the list it was
// given, and its last step takes the list apart. The elements are parts of the list, the whole list,
// closures over it or numbers; in one function two such arguments swap places and one is handed on as
// it is. Short fresh lists a hundred times, each result read after other strings were built.
let thunk f x =
    given (_u) -> f(x)

// The thunk's closures are kept in a list that is read later: its label is held by data, so it
// declines every function type it may be.
let storedThunks =
    [thunk(given (s: Str) -> s + "!")("used"), thunk(given (s: Str) -> s + "?")("kept")]

let usedThunk =
    match storedThunks with
        | t :: _ -> t
        | [] ->
            thunk(given (s: Str) -> s + "?")("none")

let str (n: Int) = Some("s" + Ashes.Text.fromInt(n))

let recursive names (xs: List(Maybe(Str))) (acc: Str) =
    match xs with
        | [] -> acc
        | Some(x) :: rest -> names(rest)(acc + x)
        | None :: rest -> names(rest)(acc + "-")

let recursive make (n: Int) =
    if n <= 0
    then []
    else str(n) :: make(n - 1)

let headOf (xs: List(Maybe(Str))) =
    match xs with
        | [] -> None
        | x :: _ -> x

let tailOf (xs: List(Maybe(Str))) =
    match xs with
        | [] -> make(2)
        | _ :: rest -> rest

let orMade (known: Maybe(List(Maybe(Str)))) (n: Int) =
    match known with
        | Some(xs) -> xs
        | None -> make(n)

let recursive noise (n: Int) (acc: Str) =
    if n <= 0
    then Ashes.Text.length(acc)
    else
        acc
        |> names([str(n)])
        |> noise(n - 1)

let recursive joinAll (xss: List(List(Maybe(Str)))) (acc: Str) =
    match xss with
        | [] -> acc
        | xs :: rest -> joinAll(rest)(acc + names(xs)(":") + ",")

let recursive run (fs: List(Unit -> Str)) (acc: Str) =
    match fs with
        | [] -> acc
        | f :: rest -> run(rest)(acc + f(Unit) + ",")

let recursive digits (xs: List(Int)) (acc: Str) =
    match xs with
        | [] -> acc
        | x :: rest -> digits(rest)(acc + Ashes.Text.fromInt(x) + ".")

let reader (xs: List(Maybe(Str))) (u: Unit) = names(xs)("r")

let recursive strings (n: Int) (known: Maybe(List(Maybe(Str)))) =
    if n <= 0
    then
        match known with
            | Some(first :: more) ->
                [first :: more
                |> tailOf
                |> headOf]
            | _ -> []
    else
        let found =
            match known with
                | Some(xs) -> xs
                | None -> make(3)
        in
            headOf(tailOf(found)) :: strings(n - 1)(Some(str(n) :: tailOf(found)))

let recursive wholes (n: Int) (known: Maybe(List(Maybe(Str)))) =
    if n <= 0
    then
        match known with
            | Some(first :: more) -> [more, first :: more]
            | _ -> []
    else
        let found =
            match known with
                | Some(xs) -> xs
                | None -> make(3)
        in
            found :: wholes(n - 1)(found
            |> tailOf
            |> Some)

let recursive lists (n: Int) (known: Maybe(List(Maybe(Str)))) =
    if n <= 0
    then
        match known with
            | Some(first :: more) -> [tailOf(first :: more), more]
            | _ -> []
    else
        let found =
            match known with
                | Some(xs) -> xs
                | None -> make(3)
        in tailOf(found) :: lists(n - 1)(Some(found))

let recursive readers (n: Int) (known: Maybe(List(Maybe(Str)))) =
    if n <= 0
    then
        match known with
            | Some(first :: more) -> [reader(more)]
            | _ -> []
    else
        let found =
            match known with
                | Some(xs) -> xs
                | None -> make(3)
        in
            reader(tailOf(found)) :: readers(n - 1)(Some(str(n) :: found))

let recursive inline (n: Int) (known: Maybe(List(Maybe(Str)))) =
    if n <= 0
    then
        match known with
            | Some(first :: more) ->
                [given (u: Unit) -> names(first :: more)("i")]
            | _ -> []
    else
        let found =
            match known with
                | Some(xs) -> xs
                | None -> make(3)
        in
            (given (u: Unit) ->
                names(tailOf(found))("w")) :: inline(n - 1)(found
            |> tailOf
            |> Some)

let recursive sizes (n: Int) (known: Maybe(List(Maybe(Str)))) =
    if n <= 0
    then
        match known with
            | Some(first :: more) ->
                [""
                |> names(first :: more)
                |> Ashes.Text.length]
            | _ -> []
    else
        let found =
            match known with
                | Some(xs) -> xs
                | None -> make(3)
        in
            Ashes.Text.length(names(found)("")) :: sizes(n - 1)(Some(str(n) :: found))

let recursive cross (n: Int) (a: Maybe(List(Maybe(Str)))) (b: Maybe(List(Maybe(Str)))) =
    if n <= 0
    then
        match a with
            | Some(first :: more) -> [more, tailOf(first :: more)]
            | _ -> []
    else
        let found =
            match a with
                | Some(xs) -> xs
                | None -> make(n)
        in
            if n % 3 == 0
            then tailOf(found) :: cross(n - 1)(b)(a)
            else
                found :: cross(n - 1)(b)(found
                |> tailOf
                |> Some)

let once (n: Int) =
    (let start =
        2
        |> make
        |> Some
    in
        let a = strings(n)(start)
        in
            let b =
                joinAll(lists(n)(start))("") + joinAll(wholes(n)(start))("w") + joinAll(cross(n)(start)(None))("x")
            in
                let c = readers(n)(start)
                in
                    let e = inline(n)(start)
                    in
                        let d = sizes(n)(start)
                        in
                            let z = noise(30)("")
                            in
                                names(a)("") + " " + b + " " + run(c)("") + run(e)("") + " " + digits(d)("") + " " + Ashes.Text.fromInt(z) + (match start with
                                    | Some(xs) -> names(xs)("+")
                                    | None -> ""))

let recursive lp (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else
        lp(i - 1)(acc + Ashes.Text.length(once(i % 7)))

Ashes.IO.print(once(4) + " " + Ashes.Text.fromInt(lp(100)(0)) + usedThunk(0))
