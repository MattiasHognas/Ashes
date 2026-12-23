// expect: 0,0/1000 0,0/1000 0,0/1000 0,0/1000 0,0/1000 0,0/1000 0,0/1000 0,0/1000 0,0/1000 0,0/1000 0,0/1000 | 2,2/1000 2,2/1000 2,1/1000 2,1/1000 4,1/1000 2,2/1000 4,1/1000 2,2/1000 4,1/1000 2,2/1000 4,1/1000 | 2,2/1000 2,2/1000 2,2/1000 2,2/1000 4,2/1000 2,2/1000 4,2/1000 2,2/1000 4,2/1000 3,2/1000 5,2/1000 | 4,4/1000 4,4/1000 4,1000/1000 4,1000/1000 8,1000/1000 4,4/1000 8,1000/1000 4,4/1000 8,1000/1000 1003,4/1000 1007,1000/1000

// A loop builds a cell over a let in one argument of its self call and passes the let itself, or a
// second cell over it consed onto a list, in another (`loop(Some(more))(more)`,
// `loop(more)(Some(more))(Some(more) :: acc)`). The other argument makes the let counted after
// the cell stored a borrow of it; the copy of the cell took a reference of its own and released
// none, while the store was given one more: one string left behind at every round. Covered: an
// option, a result, a constructor of a user type and a record, 0, 1, 2 and 1,000 rounds, read
// after other work.
type Box =
    | Cell(Str)
    | Fn(Int -> Int)

type Rec =
    | item: Str
    | n: Int

let num (n: Int) = Ashes.Text.fromInt(n)

let recursive churn n acc =
    match n with
        | 0 -> acc
        | _ -> churn(n - 1)(num(n) :: acc)

let recursive count xs (acc: Int) =
    match xs with
        | [] -> acc
        | _ :: rest -> count(rest)(acc + 1)

let size (t: Str) = Ashes.Text.length(t)

let held h =
    match h with
        | Some(t) -> size(t)
        | None -> 0

let heldOk h =
    match h with
        | Ok(t) -> size(t)
        | Error(e) -> e

let heldBox h =
    match h with
        | Cell(t) -> size(t)
        | Fn(f) -> f(0)

let heldRec h = size(h.item) + h.n

let recursive first i n view prev =
    if i == n
    then (held(view), size(prev))
    else
        let more = num(i) + "x"
        in first(i + 1)(n)(Some(more))(more)

let recursive before i n prev view =
    if i == n
    then (held(view), size(prev))
    else
        let more = num(i) + "x"
        in before(i + 1)(n)(more)(Some(more))

let recursive bare i n view acc =
    if i == n
    then (held(view), count(acc)(0))
    else
        let more = num(i) + "x"
        in bare(i + 1)(n)(Some(more))(more :: acc)

let recursive consed i n prev view acc =
    if i == n
    then (held(view) + size(prev), count(acc)(0))
    else
        let more = num(i) + "x"
        in consed(i + 1)(n)(more)(view)(Some(more) :: acc)

let recursive all i n prev view acc =
    if i == n
    then (held(view) + size(prev), count(acc)(0))
    else
        let more = num(i) + "x"
        in all(i + 1)(n)(more)(Some(more))(Some(more) :: acc)

let recursive firstOk i n view prev =
    if i == n
    then (heldOk(view), size(prev))
    else
        let more = num(i) + "x"
        in firstOk(i + 1)(n)(Ok(more))(more)

let recursive allOk i n prev view acc =
    if i == n
    then (heldOk(view) + size(prev), count(acc)(0))
    else
        let more = num(i) + "x"
        in allOk(i + 1)(n)(more)(Ok(more))(Ok(more) :: acc)

let recursive firstBox i n view prev =
    if i == n
    then (heldBox(view), size(prev))
    else
        let more = num(i) + "x"
        in firstBox(i + 1)(n)(Cell(more))(more)

let recursive allBox i n prev view acc =
    if i == n
    then (heldBox(view) + size(prev), count(acc)(0))
    else
        let more = num(i) + "x"
        in allBox(i + 1)(n)(more)(Cell(more))(Cell(more) :: acc)

let recursive firstRec i n view prev =
    if i == n
    then (heldRec(view), size(prev))
    else
        let more = num(i) + "x"
        in firstRec(i + 1)(n)(Rec(item = more, n = i))(more)

let recursive allRec i n prev view acc =
    if i == n
    then (heldRec(view) + size(prev), count(acc)(0))
    else
        let more = num(i) + "x"
        in allRec(i + 1)(n)(more)(Rec(item = more, n = i))(Rec(item = more, n = i) :: acc)

let show p =
    match p with
        | (a, b) ->
            let junk = churn(1000)([])
            in
                num(a) + "," + num(b) + "/" + num(count(junk)(0))

let options (n: Int) =
    show(first(0)(n)(None)("")) + " " + show(before(0)(n)("")(None)) + " " + show(bare(0)(n)(None)([])) + " " + show(consed(0)(n)("")(None)([])) + " " + show(all(0)(n)("")(None)([]))

let others (n: Int) =
    show(firstOk(0)(n)(Error(0))("")) + " " + show(allOk(0)(n)("")(Error(0))([])) + " " + show(firstBox(0)(n)(Cell(""))("")) + " " + show(allBox(0)(n)("")(Cell(""))([])) + " " + show(firstRec(0)(n)(Rec(item = "", n = 0))("")) + " " + show(allRec(0)(n)("")(Rec(item = "", n = 0))([]))

let run (n: Int) = options(n) + " " + others(n)

Ashes.IO.print(run(0) + " | " + run(1) + " | " + run(2) + " | " + run(1000))
