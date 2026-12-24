// expect: ak0k1k2 k2k1k0b cccc dk0k1 k1k0e 6020 1154
type Rec =
    | txt: Str
    | num: Int

type Two =
    | left: Str
    | right: Str

let tx (i: Int) = "k" + Ashes.Text.fromInt(i % 100)

let cut (s: Str) = Ashes.Text.take(s)(9)

let useR (r: Rec) = r.txt + tx(r.num)

let useT (t: Two) = t.right + t.left

let recursive one (i: Int) (n: Int) (st: Str) =
    if i == n
    then st
    else
        Rec(txt = st, num = i)
        |> useR
        |> cut
        |> one(i + 1)(n)

let recursive two (i: Int) (n: Int) (st: Str) =
    if i == n
    then st
    else
        Two(left = st, right = tx(i))
        |> useT
        |> cut
        |> two(i + 1)(n)

let recursive twice (i: Int) (n: Int) (st: Str) =
    if i == n
    then st
    else
        Two(left = st, right = st)
        |> useT
        |> cut
        |> twice(i + 1)(n)

let recursive update (i: Int) (n: Int) (st: Rec) =
    if i == n
    then st.txt
    else
        update(i + 1)(n)(Rec(txt = (st with num = i)
        |> useR
        |> cut, num = 1))

let recursive fields (i: Int) (n: Int) (st: Rec) =
    if i == n
    then st.txt
    else
        fields(i + 1)(n)(Rec(txt = Two(left = st.txt, right = tx(i))
        |> useT
        |> cut, num = i))

let recursive total (i: Int) (acc: Int) =
    if i == 0
    then acc
    else
        total(i - 1)(acc + Ashes.Text.length(one(0)(i % 4)(tx(i)) + two(0)(i % 5)(tx(i)) + twice(0)(i % 3)(tx(i)) + update(0)(i % 4)(Rec(txt = tx(i), num = i)) + fields(0)(i % 4)(Rec(txt = tx(i), num = i))))

let recursive sums (i: Int) (st: Str) (acc: Int) =
    if i == 0
    then acc
    else
        sums(i - 1)(if i % 3 == 0
        then tx(i)
        else st)(acc + Ashes.Text.length(useT(Two(left = st, right = st))))

Ashes.IO.print(one(0)(3)("a") + " " + two(0)(3)("b") + " " + twice(0)(2)("c") + " " + update(0)(2)(Rec(txt = "d", num = 7)) + " " + fields(0)(2)(Rec(txt = "e", num = 7)) + " " + Ashes.Text.fromInt(total(200)(0)) + " " + Ashes.Text.fromInt(sums(200)("x")(0)))
