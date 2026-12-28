// expect: rs1, rs2s1, rs1, rs1,   | rs1,rs2s1, rs2s1,rs2s1, rs1,rs2s1, ws1,rs2s1, 1, rs2s1,rs3s2s1, | rs1,rs2s1,rs4s2s1,rs3s4s2s1,rs2s3s4s2s1, rs2s1,rs2s1,rs2s1,rs2s1,rs2s1, rs1,rs1,rs1,rs1,rs2s3s4s2s1, ws1,ws2s1,ws4s2s1,ws3s4s2s1,rs2s3s4s2s1, 4,3,2,1, rs2s1,rs3s2s1,rs4s3s2s1,rs3s4s3s2s1,rs2s3s4s3s2s1, | 929used!
// A recursive function conses a closure onto its own result and hands itself a new cell over a list a
// let took out of its argument. The closure is built by a call over the list's tail or over another
// list, or written in place over the tail, or over a number alone, where the list is released at
// once; the next argument is the list with a new head, or the list itself. The results are run twice.
// Beside a declining thunk that data keeps.
let thunk f x =
    given (_u) -> f(x)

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

let recursive same (n: Int) (known: Maybe(List(Maybe(Str)))) =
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
            reader(tailOf(found)) :: same(n - 1)(Some(found))

let recursive other (n: Int) (known: Maybe(List(Maybe(Str)))) =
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
            reader(make(1)) :: other(n - 1)(Some(str(n) :: found))

let recursive inPlace (n: Int) (known: Maybe(List(Maybe(Str)))) =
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
            (given (u: Unit) ->
                names(tailOf(found))("w")) :: inPlace(n - 1)(Some(str(n) :: found))

let recursive numbers (n: Int) (known: Maybe(List(Maybe(Str)))) =
    if n <= 0
    then
        match known with
            | Some(first :: more) -> []
            | _ -> []
    else
        let found =
            match known with
                | Some(xs) -> xs
                | None -> make(3)
        in
            (given (u: Unit) -> Ashes.Text.fromInt(n)) :: numbers(n - 1)(Some(str(n) :: found))

let used fs =
    (let a = run(fs)("")
    in
        let z = noise(20)("")
        in
            let b = run(fs)("")
            in
                if a == b
                then a
                else a + "<>" + b + Ashes.Text.fromInt(z))

let once (n: Int) =
    Ashes.Text.join(" ")([Some(make(2))
    |> readers(n)
    |> used, Some(make(3))
    |> same(n)
    |> used, Some(make(2))
    |> other(n)
    |> used, Some(make(2))
    |> inPlace(n)
    |> used, Some(make(2))
    |> numbers(n)
    |> used, None
    |> readers(n)
    |> used])

Ashes.IO.print(once(0) + " | " + once(1) + " | " + once(4) + " | " + Ashes.Text.fromInt(12
|> once
|> Ashes.Text.byteLength) + usedThunk(0))
