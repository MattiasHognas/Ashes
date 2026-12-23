// expect: ;,;;;;;3893 s1s2s1,;s1,s1s1,;s1ms1,;s1ms1,;s1ms1,;s1s2s1,;3893 s2s2s1,s1s2s1,;s1s2,s1s1s2,s2s2,;s2ms2s1,s1ms2s1,;s2ms2s1,s1ms1,;s2ms2s1,s1ms2s1,;s1s2s1,s2s2s1,;3893 s3s2s1,s2s2s1,s1s2s1,;s1s2s3,s1s1s2s3,s2s2s3,s3s3,;s3ms3s2s1,s2ms3s2s1,s1ms3s2s1,;s3ms1,s2ms3s2s1,s1ms1,;s3ms3s2s1,s2ms3s2s1,s1ms3s2s1,;s1s2s1,s2s2s1,s3s2s1,;3893 18491 5144475
// A list cell built over a list a name holds is an element of a list a recursion or a loop builds:
// over the caller's list handed down unchanged, over a let that is itself a cell on a loop's
// parameter, behind a literal head, over one of two lists a condition chooses, over a call's result.
// Fresh lists for every call, 0, 1, 2 and more elements, read after other strings were built, and
// a hundred thousand elements once.
let str (n: Int) = "s" + Ashes.Text.fromInt(n)

let recursive make (n: Int) =
    if n <= 0
    then []
    else str(n) :: make(n - 1)

let recursive names (xs: List(Str)) (acc: Str) =
    match xs with
        | [] -> acc
        | x :: rest -> names(rest)(acc + x)

let recursive count (xs: List(Str)) (acc: Int) =
    match xs with
        | [] -> acc
        | x :: rest -> count(rest)(acc + Ashes.Text.length(x))

let recursive overParameter (n: Int) (p: List(Str)) =
    if n <= 0
    then []
    else
        (let t = str(n)
        in t :: p) :: overParameter(n - 1)(p)

let recursive carry (n: Int) (kept: List(Str)) (acc: List(List(Str))) =
    if n <= 0
    then kept :: acc
    else
        let t = str(n)
        in
            let ts = t :: kept
            in carry(n - 1)(ts)((t :: ts) :: acc)

let recursive behindLiteral (n: Int) (k: Int) =
    if n <= 0
    then []
    else
        (let t = str(n)
        in
            let ts = make(k)
            in t :: "m" :: ts) :: behindLiteral(n - 1)(k)

let recursive chosen (n: Int) (k: Int) =
    if n <= 0
    then []
    else
        (let t = str(n)
        in
            let ts = make(k)
            in
                let us = make(1)
                in
                    t :: "m" :: (if n % 2 == 0
                    then ts
                    else us)) :: chosen(n - 1)(k)

let recursive overCall (n: Int) (k: Int) =
    if n <= 0
    then []
    else
        (let t = str(n)
        in t :: "m" :: make(k)) :: overCall(n - 1)(k)

let recursive gathered (n: Int) (p: List(Str)) (acc: List(List(Str))) =
    if n <= 0
    then acc
    else
        gathered(n - 1)(p)((let t = str(n)
        in t :: p) :: acc)

let recursive noise (n: Int) (acc: Str) =
    if n <= 0
    then Ashes.Text.length(acc)
    else noise(n - 1)(acc + str(n))

let recursive all (xss: List(List(Str))) (acc: Str) =
    match xss with
        | [] -> acc
        | xs :: rest -> all(rest)(acc + names(xs)("") + ",")

let recursive total (xss: List(List(Str))) (acc: Int) =
    match xss with
        | [] -> acc
        | xs :: rest -> total(rest)(acc + count(xs)(0))

let once (n: Int) =
    (let a =
        2
        |> make
        |> overParameter(n)
    in
        let b = carry(n)([])([])
        in
            let c = behindLiteral(n)(n)
            in
                let d = chosen(n)(n)
                in
                    let e = overCall(n)(n)
                    in
                        let f =
                            gathered(n)(make(2))([])
                        in
                            let z = noise(1000)("")
                            in all(a)("") + ";" + all(b)("") + ";" + all(c)("") + ";" + all(d)("") + ";" + all(e)("") + ";" + all(f)("") + ";" + Ashes.Text.fromInt(z))

let big (n: Int) =
    total(2
    |> make
    |> overParameter(n))(0) + total(behindLiteral(n)(2))(0) + total(chosen(n)(2))(0) + total(overCall(n)(2))(0) + total(gathered(n)(make(2))([]))(0)

let recursive lp (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else
        lp(i - 1)(acc + Ashes.Text.length(once(i % 7)))

Ashes.IO.print(once(0) + " " + once(1) + " " + once(2) + " " + once(3) + " " + Ashes.Text.fromInt(lp(100)(0)) + " " + Ashes.Text.fromInt(big(100000)))
