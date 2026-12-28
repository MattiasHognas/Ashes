// expect: made:text3!text4,made:text4.text5.,kept:text9!text10,head:text12.text13.,first:text3!text4,field:text13!text14,own:text33!text34,made:text3!text4;made:text3!text4,made:text4.text5.,kept:text9!text10,head:text12.text13.,first:text3!text4,field:text13!text14,own:text33!text34,made:text3!text4;|text7!text8text8.text9.text10.text11.text13!text14|text5-1/3
// A function received as a parameter answers a value holding a closure and texts: one it makes, one of the
// program, the head of a list of either, a field, its own argument. The reader's call is lowered before the
// type of the answer is known, and the value is released once, by the reader alone.
type Shape =
    | Named(Str, Unit -> Str)
    | Many(List(Str))
    | Hollow

type Holder =
    | held: Shape
    | tag: Str

type Job =
    | go: Int -> Str
    | names: List(Str)

let text i = "text" + Ashes.Text.fromInt(i)

let make i =
    if i % 2 == 0
    then Many([text(i), text(i + 1)])
    else
        let t = text(i)
        in
            Named(text(i + 1))(given (u: Unit) -> t)

let named = make(7)

let eight = make(8)

let shapes = [make(10), make(11)]

let holder = Holder(held = make(13), tag = "h")

let recursive dotted xs =
    match xs with
        | [] -> ""
        | x :: rest -> x + "." + dotted(rest)

let show a =
    match a with
        | Named(s, f) -> f(Unit) + "!" + s
        | Many(xs) -> dotted(xs)
        | Hollow -> "-"

let fresh i st = make(i)

let program i st =
    if i == 3
    then named
    else st

let kept i st =
    match program(i)(st) with
        | Hollow -> st
        | _ -> make(i + 6)

let headOfMade i st =
    match [make(i + 9), make(i)] with
        | x :: _ -> x
        | _ -> st

let secondOfMade i st =
    match [make(i + 9), make(i)] with
        | _ :: x :: _ -> x
        | _ -> st

let headOfProgram i st =
    match shapes with
        | x :: _ -> x
        | _ -> st

let field i st = holder.held

let own i st = st

let three run =
    (let a = run(3)(Hollow)
    in show(a))

let four run =
    (let a = run(4)(Hollow)
    in show(a))

let given33 run =
    (let a =
        33
        |> make
        |> run(5)
    in show(a))

let job i st =
    Job(go = given (x) -> text(i) + "-" + Ashes.Text.fromInt(x), names = [text(i), text(i + 1)])

let recursive count xs =
    match xs with
        | [] -> 0
        | _ :: rest -> 1 + count(rest)

let worked run =
    (let a = run(5)(3)
    in
        a.go(1) + "/" + Ashes.Text.fromInt(count("x" :: a.names)))

let round n = "made:" + three(fresh) + ",made:" + four(fresh) + ",kept:" + three(kept) + ",head:" + three(headOfMade) + ",first:" + three(secondOfMade) + ",field:" + three(field) + ",own:" + given33(own) + ",made:" + three(fresh) + ";"

let recursive rounds n acc =
    if n <= 0
    then acc
    else rounds(n - 1)(acc + round(n))

Ashes.IO.print(rounds(2)("") + "|" + three(program) + show(eight) + three(headOfProgram) + show(holder.held) + "|" + worked(job))
