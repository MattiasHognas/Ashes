// expect: ran t3t1,t2
// The value of the program's last line is released at exit: a text no one reads.

let tx i = "t" + Ashes.Text.fromInt(i)

let top = [tx(1), tx(2)]

let held = tx(3)

let show = Ashes.IO.print("ran " + held + Ashes.Text.join(",")(top))

held + tx(9)
