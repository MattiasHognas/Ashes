// expect: word3word4./word3word4./word5
// A local function reads the record around it by a field alone: it is no function of its own, and is not
// declared in front of the function that holds it.
type Rec =
    | tags: List(Str)
    | name: Str

let tx (i: Int) = "word" + Ashes.Text.fromInt(i)

let recursive joined xs =
    match xs with
        | [] -> "."
        | x :: rest -> x + joined(rest)

let rec (i: Int) = Rec(tags = [tx(i), tx(i + 1)], name = tx(i + 2))

let looped (i: Int) =
    (let r = rec(i)
    in
        let recursive lp n t =
            if n == 0
            then t
            else lp(n - 1)(r.tags)
        in lp(i)([]))

let applied (i: Int) =
    (let r = rec(i)
    in
        let read (u: Int) = r.tags
        in read(1))

let named (i: Int) =
    (let r = rec(i)
    in
        let read (u: Int) = r.name
        in read(1))

Ashes.IO.print(joined(looped(3)) + "/" + joined(applied(3)) + "/" + named(3))
